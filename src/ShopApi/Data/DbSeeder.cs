using Microsoft.EntityFrameworkCore;
using ShopApi.Models;

namespace ShopApi.Data;

public static class DbSeeder
{
    /// <summary>Creates/updates the bootstrap admin from configuration (Admin__Email / Admin__Password).</summary>
    public static async Task SeedAdminAsync(AppDbContext db, string? email, string? password, string fullName)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password)) return;
        email = email.Trim().ToLowerInvariant();

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (user is null)
        {
            db.Users.Add(new User
            {
                Email = email, FullName = fullName, Role = UserRole.Admin,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(password)
            });
        }
        else user.Role = UserRole.Admin;
        await db.SaveChangesAsync();
    }

    /// <summary>Demo catalog so list endpoints have data to paginate/filter.</summary>
    public static async Task SeedCatalogAsync(AppDbContext db)
    {
        if (await db.Categories.AnyAsync()) return;

        var categories = new[]
        {
            new Category { Name = "Electronics", Description = "Gadgets and devices" },
            new Category { Name = "Books", Description = "Printed and digital books" },
            new Category { Name = "Clothing", Description = "Apparel and accessories" },
            new Category { Name = "Home", Description = "Home and kitchen" }
        };
        db.Categories.AddRange(categories);
        await db.SaveChangesAsync();

        var rng = new Random(42);
        var names = new Dictionary<string, string[]>
        {
            ["Electronics"] = ["Wireless Mouse", "Mechanical Keyboard", "USB-C Hub", "Bluetooth Speaker", "Webcam HD", "Power Bank", "Noise-Cancelling Headphones", "Smart Watch"],
            ["Books"] = ["Clean Code", "The Pragmatic Programmer", "Designing Data-Intensive Applications", "Refactoring", "Domain-Driven Design", "C# in Depth"],
            ["Clothing"] = ["Cotton T-Shirt", "Denim Jacket", "Running Shoes", "Wool Scarf", "Hoodie", "Baseball Cap"],
            ["Home"] = ["Coffee Maker", "Desk Lamp", "Cast Iron Pan", "Throw Blanket", "Water Bottle", "Air Fryer"]
        };

        foreach (var c in categories)
            foreach (var n in names[c.Name])
                db.Products.Add(new Product
                {
                    Name = n, Description = $"{n} - quality {c.Name.ToLower()} product.",
                    Price = Math.Round((decimal)(rng.NextDouble() * 190 + 10), 2),
                    Stock = rng.Next(0, 60), CategoryId = c.Id,
                    CreatedAtUtc = DateTime.UtcNow.AddMinutes(-rng.Next(1, 100000))
                });
        await db.SaveChangesAsync();
    }
}
