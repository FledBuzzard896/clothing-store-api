namespace ClothingStoreAPI.Models;

public enum UserRole { User, Manager }

public class User
{
    public int Id { get; set; }
    public string Phone { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Login { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public UserRole Role { get; set; } = UserRole.User;


    public List<Order> Orders { get; set; } = [];
}