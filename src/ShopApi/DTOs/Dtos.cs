using ShopApi.Models;

namespace ShopApi.DTOs;

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
    public bool HasNext => Page < TotalPages;
    public bool HasPrevious => Page > 1;
}

/// <summary>Shared pagination parameters (page is 1-based, pageSize max 100).</summary>
public class PagingQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
}

// ---------- Auth / Users ----------
public sealed record RegisterRequest(string Email, string Password, string FullName);
public sealed record LoginRequest(string Email, string Password);
public sealed record UserResponse(Guid Id, string Email, string FullName, UserRole Role, DateTime CreatedAtUtc);
public sealed record AuthResponse(string AccessToken, DateTime ExpiresAtUtc, UserResponse User);
public sealed record UpdateRoleRequest(UserRole Role);

public sealed class UserListQuery : PagingQuery
{
    public string? Search { get; set; }
    public UserRole? Role { get; set; }
}

// ---------- Categories ----------
public sealed record CategoryRequest(string Name, string? Description);
public sealed record CategoryResponse(int Id, string Name, string? Description);

// ---------- Products ----------
public sealed record ProductRequest(string Name, string? Description, decimal Price, int Stock, int CategoryId, bool IsActive = true);
public sealed record ProductResponse(
    int Id, string Name, string? Description, decimal Price, int Stock, bool IsActive,
    int CategoryId, string CategoryName, DateTime CreatedAtUtc);

public sealed class ProductListQuery : PagingQuery
{
    public string? Search { get; set; }
    public int? CategoryId { get; set; }
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    public bool? InStock { get; set; }
    /// <summary>name | price | createdAt</summary>
    public string SortBy { get; set; } = "createdAt";
    /// <summary>asc | desc</summary>
    public string SortDir { get; set; } = "desc";
}

// ---------- Orders ----------
public sealed record OrderItemRequest(int ProductId, int Quantity);
public sealed record CreateOrderRequest(List<OrderItemRequest> Items);
public sealed record UpdateOrderStatusRequest(OrderStatus Status);
public sealed record OrderItemResponse(int ProductId, string ProductName, decimal UnitPrice, int Quantity, decimal LineTotal);
public sealed record OrderResponse(
    int Id, Guid UserId, string UserEmail, OrderStatus Status, decimal TotalAmount,
    DateTime CreatedAtUtc, IReadOnlyList<OrderItemResponse> Items);

public sealed class OrderListQuery : PagingQuery
{
    public OrderStatus? Status { get; set; }
    /// <summary>Admin only: filter by customer.</summary>
    public Guid? UserId { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public decimal? MinTotal { get; set; }
    public string SortDir { get; set; } = "desc";
}
