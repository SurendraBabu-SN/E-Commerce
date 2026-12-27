using System.Security.Claims;
using ECommerce.Application.Cqrs;
using ECommerce.Application.Features;
using ECommerce.Payments;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECommerce.Api.Controllers;

/// <summary>Controllers are thin. They only send a command or a query to its handler.</summary>
[ApiController]
public abstract class ApiController(IDispatcher dispatcher) : ControllerBase
{
    protected int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    protected Task<T> Send<T>(IRequest<T> request) => dispatcher.Send(request, HttpContext.RequestAborted);
}

[Route("api/auth")]
public class AuthController(IDispatcher d) : ApiController(d)
{
    [HttpPost("register"), EnableRateLimiting("login")]
    public async Task<UserInfo> Register(RegisterCommand command) => await SignIn(await Send(command));

    [HttpPost("login"), EnableRateLimiting("login")]
    public async Task<UserInfo> Login(LoginCommand command) => await SignIn(await Send(command));

    [HttpPost("logout")]
    public Task Logout() => HttpContext.SignOutAsync();

    [HttpGet("me")]
    public ActionResult<UserInfo?> Me() => User.Identity?.IsAuthenticated != true
        ? NoContent()
        : new UserInfo { UserId = UserId, FullName = User.Identity.Name!, RoleName = User.FindFirstValue(ClaimTypes.Role)! };

    [HttpGet("address"), Authorize]
    public Task<AddressDto?> MyAddress() => Send(new GetMyAddressQuery(UserId));

    private async Task<UserInfo> SignIn(UserInfo user)
    {
        Claim[] claims =
        [
            new(ClaimTypes.NameIdentifier, user.UserId.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Role, user.RoleName)
        ];
        await HttpContext.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
        return user;
    }
}

[Route("api/products")]
public class ProductsController(IDispatcher d) : ApiController(d)
{
    [HttpGet]
    public Task<IEnumerable<ProductDto>> List(string? search, string? category) => Send(new GetProductsQuery(search, category));
}

[Route("api/orders"), Authorize]
public class OrdersController(IDispatcher d) : ApiController(d)
{
    public record ReturnBody(int SalesOrderItemId, int Quantity, string Reason);

    [HttpGet]
    public Task<IEnumerable<OrderRow>> Mine() => Send(new GetOrdersQuery(UserId));

    [HttpGet("{id:int}")]
    public Task<OrderDetail> One(int id) => Send(new GetOrderQuery(UserId, id));

    [HttpPost]
    public Task<int> Place(PlaceOrderCommand command) => Send(command with { UserId = UserId });

    [HttpPost("{id:int}/cancel")]
    public Task<bool> Cancel(int id) => Send(new CancelOrderCommand(UserId, id));

    [HttpPost("returns")]
    public async Task<object> Return(ReturnBody b) => new { number = await Send(new RequestReturnCommand(UserId, b.SalesOrderItemId, b.Quantity, b.Reason)) };
}

[Route("api/payments")]
public class PaymentsController(IDispatcher d) : ApiController(d)
{
    public record StartBody(int OrderId, string Method);

    [HttpPost("start"), Authorize]
    public Task<StartPaymentResult> Start(StartBody b) => Send(new StartPaymentCommand(UserId, b.OrderId, b.Method));

    [HttpPost("{id:int}/confirm"), Authorize]
    public Task<ConfirmPaymentResult> Confirm(int id, PaymentProof proof) => Send(new ConfirmPaymentCommand(UserId, id, proof));

    /// <summary>Razorpay calls this address. There is no login, so the signature is checked instead.</summary>
    [HttpPost("webhook/razorpay"), RequestSizeLimit(200_000)]
    public async Task<IActionResult> Webhook()
    {
        using var body = new MemoryStream();
        await Request.Body.CopyToAsync(body, HttpContext.RequestAborted);
        await Send(new PaymentWebhookCommand(body.ToArray(), Request.Headers["X-Razorpay-Signature"]));
        return Ok();
    }
}

[Route("api/admin"), Authorize(Policy = "Staff")]
public class AdminController(IDispatcher d) : ApiController(d)
{
    public record DeliveryBody(string Status, string? CourierName, string? TrackingNumber, bool CashCollected);
    public record ReturnStepBody(string Status, bool Restock);
    public record SupplierPaymentBody(string Reference);

    [HttpGet("dashboard")]
    public Task<DashboardDto> Dashboard() => Send(new GetDashboardQuery());

    [HttpGet("products")]
    public Task<IEnumerable<StaffProductDto>> Products() => Send(new GetStaffProductsQuery());

    [HttpPost("products")]
    public Task<int> SaveProduct(SaveProductCommand command) => Send(command);

    [HttpGet("orders")]
    public Task<IEnumerable<OrderRow>> Orders() => Send(new GetOrdersQuery(null));

    [HttpGet("orders/{id:int}")]
    public Task<OrderDetail> Order(int id) => Send(new GetOrderQuery(null, id));

    [HttpPost("orders/{id:int}/delivery")]
    public Task<bool> Delivery(int id, DeliveryBody b) =>
        Send(new UpdateDeliveryCommand(id, b.Status, b.CourierName, b.TrackingNumber, b.CashCollected, UserId));

    [HttpGet("returns")]
    public Task<IEnumerable<ReturnRow>> Returns() => Send(new GetReturnsQuery());

    [HttpPost("returns/{id:int}")]
    public Task<bool> ReturnStep(int id, ReturnStepBody b) => Send(new UpdateReturnCommand(id, b.Status, b.Restock));

    [HttpGet("purchases")]
    public Task<IEnumerable<PurchaseRow>> Purchases() => Send(new GetPurchasesQuery());

    [HttpPost("purchases")]
    public async Task<object> CreatePurchase(CreatePurchaseCommand command) => new { number = await Send(command with { StaffUserId = UserId }) };

    [HttpPost("purchases/{id:int}/receive")]
    public Task<bool> ReceivePurchase(int id) => Send(new ReceivePurchaseCommand(id));

    [HttpPost("purchases/{id:int}/pay")]
    public Task<bool> PaySupplier(int id, SupplierPaymentBody b) => Send(new PaySupplierCommand(id, b.Reference));

    [HttpGet("records/{table}")]
    public Task<IEnumerable<object>> Records(string table) => Send(new GetRecordsQuery(table));
}
