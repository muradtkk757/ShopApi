using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ShopApi.DTOs;
using ShopApi.Models;
using ShopApi.Options;
using ShopApi.Services;

namespace ShopApi.Controllers;

public static class ClaimsExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(TokenService.SubjectClaim), out var id) ? id : Guid.Empty;

    public static bool IsAdmin(this ClaimsPrincipal user) => user.IsInRole(nameof(UserRole.Admin));
}

public static class Policies
{
    public const string Admin = "AdminOnly";
}

[ApiController, Route("api/auth"), Tags("Auth")]
public sealed class AuthController(AuthService auth, UserService users) : ControllerBase
{
    /// <summary>Register a new customer account (role: User).</summary>
    [HttpPost("register")]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await auth.RegisterAsync(request, ct));

    /// <summary>Log in and receive a JWT access token.</summary>
    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken ct) =>
        Ok(await auth.LoginAsync(request, ct));

    /// <summary>Current authenticated user.</summary>
    [HttpGet("me"), Authorize]
    public async Task<ActionResult<UserResponse>> Me(CancellationToken ct) =>
        Ok(await users.GetAsync(User.GetUserId(), ct));
}

[ApiController, Route("api/users"), Authorize(Policy = Policies.Admin), Tags("Users (admin)")]
public sealed class UsersController(UserService users) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResponse<UserResponse>>> List([FromQuery] UserListQuery query, CancellationToken ct) =>
        Ok(await users.ListAsync(query, ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<UserResponse>> Get(Guid id, CancellationToken ct) => Ok(await users.GetAsync(id, ct));

    /// <summary>Promote or demote a user.</summary>
    [HttpPatch("{id:guid}/role")]
    public async Task<ActionResult<UserResponse>> UpdateRole(Guid id, UpdateRoleRequest request, CancellationToken ct) =>
        Ok(await users.UpdateRoleAsync(id, request.Role, User.GetUserId(), ct));
}

[ApiController, Route("api/categories"), Tags("Categories")]
public sealed class CategoriesController(CatalogService catalog) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CategoryResponse>>> List(CancellationToken ct) => Ok(await catalog.ListCategoriesAsync(ct));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<CategoryResponse>> Get(int id, CancellationToken ct) => Ok(await catalog.GetCategoryAsync(id, ct));

    [HttpPost, Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<CategoryResponse>> Create(CategoryRequest request, CancellationToken ct)
    {
        var created = await catalog.CreateCategoryAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpPut("{id:int}"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<CategoryResponse>> Update(int id, CategoryRequest request, CancellationToken ct) =>
        Ok(await catalog.UpdateCategoryAsync(id, request, ct));

    [HttpDelete("{id:int}"), Authorize(Policy = Policies.Admin)]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        await catalog.DeleteCategoryAsync(id, ct);
        return NoContent();
    }
}

[ApiController, Route("api/products"), Tags("Products")]
public sealed class ProductsController(CatalogService catalog) : ControllerBase
{
    /// <summary>Public, paginated product list with search, category, price, stock filters and sorting.</summary>
    [HttpGet]
    public async Task<ActionResult<PagedResponse<ProductResponse>>> List([FromQuery] ProductListQuery query, CancellationToken ct) =>
        Ok(await catalog.ListProductsAsync(query, User.IsAdmin(), ct));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ProductResponse>> Get(int id, CancellationToken ct) =>
        Ok(await catalog.GetProductAsync(id, User.IsAdmin(), ct));

    [HttpPost, Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<ProductResponse>> Create(ProductRequest request, CancellationToken ct)
    {
        var created = await catalog.CreateProductAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpPut("{id:int}"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<ProductResponse>> Update(int id, ProductRequest request, CancellationToken ct) =>
        Ok(await catalog.UpdateProductAsync(id, request, ct));

    [HttpDelete("{id:int}"), Authorize(Policy = Policies.Admin)]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        await catalog.DeleteProductAsync(id, ct);
        return NoContent();
    }
}

[ApiController, Route("api/orders"), Authorize, Tags("Orders")]
public sealed class OrdersController(OrderService orders) : ControllerBase
{
    /// <summary>Place an order. Stock is reserved immediately.</summary>
    [HttpPost]
    public async Task<ActionResult<OrderResponse>> Create(CreateOrderRequest request, CancellationToken ct)
    {
        var created = await orders.CreateAsync(User.GetUserId(), request, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>Users see their own orders; admins see all orders.</summary>
    [HttpGet]
    public async Task<ActionResult<PagedResponse<OrderResponse>>> List([FromQuery] OrderListQuery query, CancellationToken ct) =>
        Ok(await orders.ListAsync(query, User.GetUserId(), User.IsAdmin(), ct));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<OrderResponse>> Get(int id, CancellationToken ct) =>
        Ok(await orders.GetAsync(id, User.GetUserId(), User.IsAdmin(), ct));

    /// <summary>Cancel an order (owner while Pending, or admin). Stock is restored.</summary>
    [HttpPost("{id:int}/cancel")]
    public async Task<ActionResult<OrderResponse>> Cancel(int id, CancellationToken ct) =>
        Ok(await orders.CancelAsync(id, User.GetUserId(), User.IsAdmin(), ct));

    /// <summary>Admin: move an order through Pending → Paid → Shipped → Delivered.</summary>
    [HttpPatch("{id:int}/status"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<OrderResponse>> UpdateStatus(int id, UpdateOrderStatusRequest request, CancellationToken ct) =>
        Ok(await orders.UpdateStatusAsync(id, request.Status, ct));
}
