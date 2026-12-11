namespace ClothingStoreAPI.Models;

public class Size
{
    public int Id { get; set; }
    public string Letter { get; set; } = string.Empty;
    public int Numeric { get; set; }

    public List<ClothingSize> Clothes { get; set; } = [];
}