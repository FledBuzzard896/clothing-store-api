using ClothingStoreAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace ClothingStoreAPI.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        // Связываем наши C# классы с таблицами в БД
        public DbSet<User> Users { get; set; }
        public DbSet<Clothing> Clothes { get; set; }
        public DbSet<Size> Sizes { get; set; }
        public DbSet<ClothingSize> ClothingSizes { get; set; }
        public DbSet<Order> Orders { get; set; }
        public DbSet<OrderItem> OrderItems { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Enum'ы (Role, Status) 
            // в базе хранятся как строки (NVARCHAR)
            modelBuilder.Entity<User>().Property(u => u.Role).HasConversion<string>();
            modelBuilder.Entity<Order>().Property(o => o.Status).HasConversion<string>();
        }
    }
}
