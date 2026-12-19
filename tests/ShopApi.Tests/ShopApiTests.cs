using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ShopApi.Data;
using ShopApi.Models;

namespace ShopApi.Tests;

internal static class HttpClientExtensions
{
    public static Task<HttpResponseMessage> PatchAsJsonAsync<T>(this HttpClient client, string url, T value) =>
        client.PatchAsync(url, JsonContent.Create(value));
}

public sealed class ShopApiTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;
    public ShopApiTests(CustomWebApplicationFactory factory) => _factory = factory;

    private const string Password = "Passw0rdOk";

    private async Task<(HttpClient Client, Guid UserId)> NewUserAsync(bool admin = false)
    {
        var client = _factory.CreateClient();
        var email = $"u{Guid.NewGuid():N}@test.com";
        var reg = await client.PostAsJsonAsync("/api/auth/register", new { email, password = Password, fullName = "Test User" });
        Assert.Equal(HttpStatusCode.Created, reg.StatusCode);

        if (admin)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Single(u => u.Email == email).Role = UserRole.Admin;
            await db.SaveChangesAsync();
        }

        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        var body = await login.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("accessToken").GetString());
        return (client, body.GetProperty("user").GetProperty("id").GetGuid());
    }

    private static async Task<int> CreateProductAsync(HttpClient admin, string name, decimal price, int stock, int categoryId)
    {
        var res = await admin.PostAsJsonAsync("/api/products", new { name, price, stock, categoryId });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static async Task<int> CreateCategoryAsync(HttpClient admin, string name)
    {
        var res = await admin.PostAsJsonAsync("/api/categories", new { name });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    [Fact]
    public async Task Register_Duplicate_Email_Returns_409_And_Weak_Password_400()
    {
        var client = _factory.CreateClient();
        var email = $"dup{Guid.NewGuid():N}@test.com";
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/auth/register", new { email, password = Password, fullName = "A" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/auth/register", new { email, password = Password, fullName = "A" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/register", new { email = "x@y.com", password = "short", fullName = "A" })).StatusCode);
    }

    [Fact]
    public async Task Login_With_Wrong_Password_Returns_401()
    {
        var client = _factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/auth/login", new { email = "nobody@test.com", password = "Whatever123" });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Protected_Routes_Require_Token_And_Admin_Routes_Require_Admin_Role()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync("/api/orders")).StatusCode);

        var (user, _) = await NewUserAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/categories", new { name = "Nope" })).StatusCode);

        var (admin, _) = await NewUserAsync(admin: true);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task Product_List_Supports_Pagination_Filtering_And_Sorting()
    {
        var (admin, _) = await NewUserAsync(admin: true);
        var cat = await CreateCategoryAsync(admin, $"Cat{Guid.NewGuid():N}");
        for (var i = 1; i <= 5; i++) await CreateProductAsync(admin, $"Widget {i}", i * 10, i, cat);

        var anon = _factory.CreateClient();
        var page = await (await anon.GetAsync($"/api/products?categoryId={cat}&pageSize=2&page=2&sortBy=price&sortDir=asc"))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(5, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(3, page.GetProperty("totalPages").GetInt32());
        Assert.Equal(2, page.GetProperty("items").GetArrayLength());
        Assert.Equal(30m, page.GetProperty("items")[0].GetProperty("price").GetDecimal());

        var filtered = await (await anon.GetAsync($"/api/products?categoryId={cat}&minPrice=20&maxPrice=40&search=widget"))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, filtered.GetProperty("totalCount").GetInt32());

        Assert.Equal(HttpStatusCode.BadRequest, (await anon.GetAsync("/api/products?pageSize=1000")).StatusCode);
    }

    [Fact]
    public async Task Order_Reserves_Stock_Rejects_Oversell_And_Cancel_Restores_Stock()
    {
        var (admin, _) = await NewUserAsync(admin: true);
        var (user, _) = await NewUserAsync();
        var cat = await CreateCategoryAsync(admin, $"Cat{Guid.NewGuid():N}");
        var product = await CreateProductAsync(admin, "Gadget", 25.50m, 5, cat);

        var tooMany = await user.PostAsJsonAsync("/api/orders", new { items = new[] { new { productId = product, quantity = 6 } } });
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);

        var ok = await user.PostAsJsonAsync("/api/orders", new { items = new[] { new { productId = product, quantity = 2 }, new { productId = product, quantity = 1 } } });
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        var order = await ok.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(76.5m, order.GetProperty("totalAmount").GetDecimal());
        var orderId = order.GetProperty("id").GetInt32();

        var stock = (await (await admin.GetAsync($"/api/products/{product}")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("stock").GetInt32();
        Assert.Equal(2, stock);

        var cancel = await user.PostAsync($"/api/orders/{orderId}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        stock = (await (await admin.GetAsync($"/api/products/{product}")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("stock").GetInt32();
        Assert.Equal(5, stock);

        Assert.Equal(HttpStatusCode.Conflict, (await user.PostAsync($"/api/orders/{orderId}/cancel", null)).StatusCode);
    }

    [Fact]
    public async Task Users_Only_See_Own_Orders_While_Admin_Sees_All()
    {
        var (admin, _) = await NewUserAsync(admin: true);
        var (alice, _) = await NewUserAsync();
        var (bob, _) = await NewUserAsync();
        var cat = await CreateCategoryAsync(admin, $"Cat{Guid.NewGuid():N}");
        var product = await CreateProductAsync(admin, "Thing", 10, 50, cat);

        var res = await alice.PostAsJsonAsync("/api/orders", new { items = new[] { new { productId = product, quantity = 1 } } });
        var aliceOrderId = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/orders/{aliceOrderId}")).StatusCode);
        var bobList = await (await bob.GetAsync("/api/orders")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, bobList.GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/orders/{aliceOrderId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.PatchAsJsonAsync($"/api/orders/{aliceOrderId}/status", new { status = "Paid" })).StatusCode);

        // Admin workflow: Pending -> Paid -> Shipped; invalid jump is rejected.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PatchAsJsonAsync($"/api/orders/{aliceOrderId}/status", new { status = "Delivered" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PatchAsJsonAsync($"/api/orders/{aliceOrderId}/status", new { status = "Paid" })).StatusCode);
        // Customers cannot cancel after payment.
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.PostAsync($"/api/orders/{aliceOrderId}/cancel", null)).StatusCode);

        var filtered = await (await admin.GetAsync("/api/orders?status=Paid&pageSize=5")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(filtered.GetProperty("totalCount").GetInt32() >= 1);
    }
}
