using Microsoft.EntityFrameworkCore;
using ShopApi.Data;
using ShopApi.DTOs;
using ShopApi.Exceptions;
using ShopApi.Models;

namespace ShopApi.Services;

public sealed class OrderService(AppDbContext db)
{
    // Allowed forward transitions managed by admins. Cancellation is handled separately (restores stock).
    private static readonly Dictionary<OrderStatus, OrderStatus[]> Transitions = new()
    {
        [OrderStatus.Pending] = [OrderStatus.Paid, OrderStatus.Cancelled],
        [OrderStatus.Paid] = [OrderStatus.Shipped, OrderStatus.Cancelled],
        [OrderStatus.Shipped] = [OrderStatus.Delivered],
        [OrderStatus.Delivered] = [],
        [OrderStatus.Cancelled] = []
    };

    private static OrderResponse ToResponse(Order o) => new(
        o.Id, o.UserId, o.User?.Email ?? string.Empty, o.Status, o.TotalAmount, o.CreatedAtUtc,
        o.Items.Select(i => new OrderItemResponse(i.ProductId, i.ProductName, i.UnitPrice, i.Quantity, i.UnitPrice * i.Quantity)).ToList());

    private IQueryable<Order> Orders() => db.Orders.Include(o => o.User).Include(o => o.Items);

    public async Task<OrderResponse> CreateAsync(Guid userId, CreateOrderRequest request, CancellationToken ct)
    {
        var requested = request.Items.GroupBy(i => i.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
        var ids = requested.Keys.ToList();
        var products = await db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);

        var errors = new Dictionary<string, string[]>();
        foreach (var (productId, qty) in requested)
        {
            if (!products.TryGetValue(productId, out var p) || !p.IsActive)
                errors[$"items[{productId}]"] = [$"Product {productId} is not available."];
            else if (p.Stock < qty)
                errors[$"items[{productId}]"] = [$"Only {p.Stock} unit(s) of '{p.Name}' in stock, requested {qty}."];
        }
        if (errors.Count > 0) throw new AppValidationException(errors);

        var order = new Order { UserId = userId };
        foreach (var (productId, qty) in requested)
        {
            var p = products[productId];
            p.Stock -= qty;
            order.Items.Add(new OrderItem { ProductId = p.Id, ProductName = p.Name, UnitPrice = p.Price, Quantity = qty });
        }
        order.TotalAmount = order.Items.Sum(i => i.UnitPrice * i.Quantity);

        db.Orders.Add(order);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("Stock changed while placing the order. Please try again.");
        }
        return await GetAsync(order.Id, userId, isAdmin: false, ct);
    }

    public async Task<OrderResponse> GetAsync(int id, Guid userId, bool isAdmin, CancellationToken ct)
    {
        var order = await Orders().AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, ct);
        // Do not reveal other users' orders exist.
        if (order is null || (!isAdmin && order.UserId != userId))
            throw new NotFoundException($"Order {id} was not found.");
        return ToResponse(order);
    }

    public async Task<PagedResponse<OrderResponse>> ListAsync(OrderListQuery q, Guid userId, bool isAdmin, CancellationToken ct)
    {
        var query = Orders().AsNoTracking().AsQueryable();

        // Role-based scoping: users only ever see their own orders.
        if (!isAdmin) query = query.Where(o => o.UserId == userId);
        else if (q.UserId.HasValue) query = query.Where(o => o.UserId == q.UserId);

        if (q.Status.HasValue) query = query.Where(o => o.Status == q.Status);
        if (q.From.HasValue) query = query.Where(o => o.CreatedAtUtc >= q.From.Value.ToUniversalTime());
        if (q.To.HasValue) query = query.Where(o => o.CreatedAtUtc <= q.To.Value.ToUniversalTime());
        if (q.MinTotal.HasValue) query = query.Where(o => o.TotalAmount >= q.MinTotal);

        query = q.SortDir.Equals("asc", StringComparison.OrdinalIgnoreCase)
            ? query.OrderBy(o => o.CreatedAtUtc).ThenBy(o => o.Id)
            : query.OrderByDescending(o => o.CreatedAtUtc).ThenByDescending(o => o.Id);

        var total = await query.CountAsync(ct);
        var items = await query.Skip((q.Page - 1) * q.PageSize).Take(q.PageSize).ToListAsync(ct);
        return new PagedResponse<OrderResponse>(items.Select(ToResponse).ToList(), q.Page, q.PageSize, total);
    }

    public async Task<OrderResponse> CancelAsync(int id, Guid userId, bool isAdmin, CancellationToken ct)
    {
        var order = await Orders().FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null || (!isAdmin && order.UserId != userId))
            throw new NotFoundException($"Order {id} was not found.");
        if (order.Status == OrderStatus.Cancelled)
            throw new ConflictException("Order is already cancelled.");
        if (!isAdmin && order.Status != OrderStatus.Pending)
            throw new ForbiddenException("Only pending orders can be cancelled by the customer.");
        await ApplyStatusAsync(order, OrderStatus.Cancelled, ct);
        return ToResponse(order);
    }

    public async Task<OrderResponse> UpdateStatusAsync(int id, OrderStatus status, CancellationToken ct)
    {
        var order = await Orders().FirstOrDefaultAsync(o => o.Id == id, ct)
            ?? throw new NotFoundException($"Order {id} was not found.");
        await ApplyStatusAsync(order, status, ct);
        return ToResponse(order);
    }

    private async Task ApplyStatusAsync(Order order, OrderStatus next, CancellationToken ct)
    {
        if (!Transitions[order.Status].Contains(next))
            throw new ConflictException($"Cannot change order status from {order.Status} to {next}.");

        if (next == OrderStatus.Cancelled)
        {
            var ids = order.Items.Select(i => i.ProductId).ToList();
            var products = await db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
            foreach (var item in order.Items)
                if (products.TryGetValue(item.ProductId, out var p)) p.Stock += item.Quantity;
        }

        order.Status = next;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("The order or stock changed concurrently. Please retry.");
        }
    }
}
