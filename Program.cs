using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using ClothingStoreAPI.Data;
using ClothingStoreAPI.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// 1. ПОДКЛЮЧЕНИЕ БД 
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));


// 2. НАСТРОЙКА JWT 
var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!));

var validation = new TokenValidationParameters
{
    ValidateIssuer = true,
    ValidIssuer = builder.Configuration["Jwt:Issuer"],
    ValidateAudience = true,
    ValidAudience = builder.Configuration["Jwt:Audience"],
    ValidateIssuerSigningKey = true,
    IssuerSigningKey = key,
    ValidateLifetime = true,
    ClockSkew = TimeSpan.Zero,
    NameClaimType = "name",
    RoleClaimType = "role"
};

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = validation;
    });
builder.Services.AddAuthorization();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
});

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();


// 3. ФУНКЦИЯ СОЗДАНИЯ ТОКЕНА 
string CreateToken(User user)
{
    var claims = new[]
    {
        new Claim("sub", user.Id.ToString()),
        new Claim("name", user.Login),
        new Claim("role", user.Role.ToString())
    };

    var token = new JwtSecurityToken(
        issuer: builder.Configuration["Jwt:Issuer"],
        audience: builder.Configuration["Jwt:Audience"],
        claims: claims,
        expires: DateTime.UtcNow.AddHours(2),
        signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

    return new JwtSecurityTokenHandler().WriteToken(token);
}


// Авторизация (Логин)
app.MapPost("/api/auth/login", async (AppDbContext db, LoginRequest request) =>
{
    var user = await db.Users.FirstOrDefaultAsync(u => u.Login == request.Login);
    if (user == null) return Results.Unauthorized();

    // Используем PasswordHasher, как в конспекте 11-API
    var hasher = new PasswordHasher<User>();
    var result = hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);

    if (result == PasswordVerificationResult.Failed) return Results.Unauthorized();

    return Results.Ok(new
    {
        access_token = CreateToken(user),
        token_type = "Bearer"
    });
}).AllowAnonymous();


// Регистрация (чтобы создать пароль через PasswordHasher)
app.MapPost("/api/auth/register", async (AppDbContext db, RegisterRequest request) =>
{
    if (await db.Users.AnyAsync(u => u.Login == request.Login)) return Results.BadRequest("Логин занят");

    var user = new User
    {
        Login = request.Login,
        Phone = request.Phone,
        Address = request.Address,
        Role = UserRole.User
    };

    var hasher = new PasswordHasher<User>();
    user.PasswordHash = hasher.HashPassword(user, request.Password);

    db.Users.Add(user);
    await db.SaveChangesAsync();
    return Results.Ok("Пользователь создан");
}).AllowAnonymous();


// Получить список всей одежды (доступно всем)
app.MapGet("/api/clothing", async (AppDbContext db) =>
{
    var clothes = await db.Clothes
        .Include(c => c.Sizes).ThenInclude(s => s.Size)
        .ToListAsync();
    return Results.Json(clothes);
}).AllowAnonymous();


// Поиск одежды по названию
app.MapGet("/api/clothing/search", async (AppDbContext db, string query) =>
{
    var clothes = await db.Clothes
        .Where(c => c.Name.ToLower().Contains(query.ToLower()))
        .Include(c => c.Sizes).ThenInclude(s => s.Size)
        .ToListAsync();
    return Results.Json(clothes);
}).AllowAnonymous();


// Создать заказ (Только авторизованные)
app.MapPost("/api/orders", async (AppDbContext db, ClaimsPrincipal userPrincipal, CreateOrderRequest request) =>
{
    // Получаем ID пользователя из токена
    var userIdStr = userPrincipal.FindFirst("sub")?.Value;
    if (userIdStr == null) return Results.Unauthorized();
    int userId = int.Parse(userIdStr);

    // Логика создания заказа
    var order = new Order { UserId = userId, Status = OrderStatus.Created };

    foreach (var item in request.Items)
    {
        var cs = await db.ClothingSizes.Include(c => c.Clothing).FirstOrDefaultAsync(x => x.Id == item.ClothingSizeId);
        if (cs == null || !cs.Clothing.IsAvailable || cs.StockQuantity < item.Quantity)
            return Results.BadRequest("Товара не хватает или он недоступен");

        cs.StockQuantity -= item.Quantity;
        cs.Clothing.PurchaseCount += item.Quantity;

        order.Items.Add(new OrderItem { ClothingSizeId = cs.Id, Quantity = item.Quantity, UnitPrice = cs.Clothing.Price });
    }

    db.Orders.Add(order);
    await db.SaveChangesAsync();
    return Results.Ok(order);
}).RequireAuthorization();


app.MapGet("/api/orders", async (AppDbContext db, string status) =>
{
    if (!Enum.TryParse<OrderStatus>(status, true, out var parsedStatus))
        return Results.BadRequest("Неизвестный статус");

    var orders = await db.Orders
        .Where(o => o.Status == parsedStatus)
        .Include(o => o.Items).ThenInclude(i => i.ClothingSize).ThenInclude(cs => cs.Clothing)
        .ToListAsync();

    return Results.Json(orders);
}).RequireAuthorization();


app.MapGet("/api/orders/user/{userId}", async (AppDbContext db, int userId) =>
{
    var orders = await db.Orders
        .Where(o => o.UserId == userId)
        .Include(o => o.Items).ThenInclude(i => i.ClothingSize).ThenInclude(cs => cs.Clothing)
        .ToListAsync();

    return Results.Json(orders);
}).RequireAuthorization();


// Изменить статус заказа (Только менеджер)
app.MapPatch("/api/orders/{id}/status", async (AppDbContext db, int id, string newStatus) =>
{
    var order = await db.Orders.FindAsync(id);
    if (order == null) return Results.NotFound();

    if (Enum.TryParse<OrderStatus>(newStatus, true, out var status))
    {
        order.Status = status;
        await db.SaveChangesAsync();
        return Results.Ok(order);
    }
    return Results.BadRequest("Неверный статус");
}).RequireAuthorization(policy => policy.RequireRole("Manager"));


app.MapPatch("/api/clothing/sizes/{id}/stock", async (AppDbContext db, int id, int quantity) =>
{
    var cs = await db.ClothingSizes.FindAsync(id);
    if (cs == null) return Results.NotFound();

    cs.StockQuantity = quantity;
    await db.SaveChangesAsync();
    return Results.Ok();
}).RequireAuthorization(policy => policy.RequireRole("Manager"));


app.MapPatch("/api/clothing/{id}/availability", async (AppDbContext db, int id, bool isAvailable) =>
{
    var clothing = await db.Clothes.FindAsync(id);
    if (clothing == null) return Results.NotFound();

    clothing.IsAvailable = isAvailable;
    await db.SaveChangesAsync();
    return Results.Ok();
}).RequireAuthorization(policy => policy.RequireRole("Manager"));


app.Run();


public record LoginRequest(string Login, string Password);
public record RegisterRequest(string Login, string Password, string Phone, string Address);
public record CreateOrderRequest(List<OrderItemRequest> Items);
public record OrderItemRequest(int ClothingSizeId, int Quantity);