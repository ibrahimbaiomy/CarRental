using CarRental.Core.Attachments;
using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Fleet;
using CarRental.Core.Handovers;
using CarRental.Core.Incidents;
using CarRental.Core.Maintenance;
using CarRental.Core.Notifications;
using CarRental.Core.Reports;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Demo;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Users;

/// <summary>
/// Permission review (D14): one test per row of the role matrix in Instructions §5. Each row calls the real service
/// as every role's demo account and expects <see cref="CommonErrors.Forbidden"/> exactly for the roles without the
/// right. The calls never change data: unknown ids, stale row versions or invalid values make the allowed roles stop
/// at NotFound, Stale or a validation error, which proves the refusal comes from the role check and not the data.
/// Which sections and reports a role sees inside the dashboard and the reports page is covered by the Reports tests.
/// </summary>
public class RoleMatrixTests : IClassFixture<DemoFixture>
{
    private const int Missing = int.MaxValue;
    private static readonly byte[] Stale = new byte[8];

    private const string A = AppRoles.Admin;
    private const string O = AppRoles.Operations;
    private const string Acc = AppRoles.Accountant;
    private const string R = AppRoles.Reception;
    private const string C = AppRoles.Customer;

    private readonly CoreServicesFixture _core;

    public RoleMatrixTests(DemoFixture fixture)
    {
        Assert.True(fixture.Seeded);
        _core = fixture.Core;
    }

    [Fact]
    public async Task Settings_users_and_roles_Admin_only()
    {
        await Expect([A], sp => sp.GetRequiredService<SettingsService>().GetAsync());
        var settings = await AsAdminAsync(sp => sp.GetRequiredService<SettingsService>().GetAsync());
        settings.ConfirmationMode = ConfirmationMode.AutoOnPayment; // invalid with AfterConfirmation: nothing is saved
        await Expect([A], sp => sp.GetRequiredService<SettingsService>().SaveAsync(settings));
        await Expect([A], sp => sp.GetRequiredService<SettingsService>().RemoveLogoAsync(), mutates: true);
        await Expect([A], sp => sp.GetRequiredService<UserManagementService>().ListStaffAsync(new StaffFilterDto()));
        await Expect([A], sp => sp.GetRequiredService<UserManagementService>().GetStaffAsync(Missing));
        await Expect([A], sp => sp.GetRequiredService<UserManagementService>().UnlockAsync(Missing));
        await Expect([A], sp => sp.GetRequiredService<UserManagementService>().SendPasswordEmailAsync(Missing, "en"));
    }

    [Fact]
    public async Task Cars_categories_images_Admin_Operations_manage_Reception_views()
    {
        await Expect([A, O, R], sp => sp.GetRequiredService<FleetService>().ListCarsAsync(new CarFilterDto()));
        await Expect([A, O, R], sp => sp.GetRequiredService<FleetService>().ListCategoriesAsync());
        await Expect([A, O, R], sp => sp.GetRequiredService<FleetService>().GetCarAsync(Missing));
        await Expect([A, O], sp => sp.GetRequiredService<FleetService>().SaveCategoryAsync(new CategoryEditDto { Id = Missing }));
        await Expect([A, O], sp => sp.GetRequiredService<FleetService>().DeleteCategoryAsync(Missing));
        await Expect([A, O], sp => sp.GetRequiredService<FleetService>().SaveCarAsync(new CarEditDto { Id = Missing }));
        await Expect([A, O], sp => sp.GetRequiredService<FleetService>().DeleteCarAsync(Missing));
        await Expect([A, O], sp => sp.GetRequiredService<FleetService>().AddImageAsync(Missing, new MemoryStream([1, 2, 3])));
        await Expect([A, O], sp => sp.GetRequiredService<FleetService>().SetPrimaryImageAsync(Missing));
        await Expect([A, O], sp => sp.GetRequiredService<FleetService>().MoveImageAsync(Missing, 1));
        await Expect([A, O], sp => sp.GetRequiredService<FleetService>().DeleteImageAsync(Missing));
    }

    [Fact]
    public async Task Maintenance_Admin_Operations_manage_Reception_views()
    {
        await Expect([A, O, R], sp => sp.GetRequiredService<MaintenanceService>().ListAsync(new MaintenanceFilterDto()));
        await Expect([A, O, R], sp => sp.GetRequiredService<MaintenanceService>().GetAsync(Missing));
        await Expect([A, O], sp => sp.GetRequiredService<MaintenanceService>().SaveAsync(
            new MaintenanceEditDto { Id = Missing, CarId = Missing, StartLocal = DateTime.Today, EndLocal = DateTime.Today.AddDays(1) }, acceptOverlap: false));
        await Expect([A, O], sp => sp.GetRequiredService<MaintenanceService>().CloseAsync(Missing, Stale));
        await Expect([A, O], sp => sp.GetRequiredService<MaintenanceService>().DeleteAsync(Missing));
        await Expect([A, O], sp => sp.GetRequiredService<MaintenanceService>().UploadFileAsync(Missing, "a.pdf", new MemoryStream([1, 2, 3])));
        await Expect([A, O], sp => sp.GetRequiredService<MaintenanceService>().DeleteFileAsync(Missing, Missing));
    }

    [Fact]
    public async Task Customers_staff_edit_Accountant_views_renter_only_own_profile()
    {
        await Expect([A, O, Acc, R], sp => sp.GetRequiredService<CustomerService>().ListAsync(new CustomerFilterDto()));
        await Expect([A, O, Acc, R], sp => sp.GetRequiredService<CustomerService>().GetAsync(Missing));
        await Expect([A, O, R], sp => sp.GetRequiredService<CustomerService>().SaveAsync(new CustomerEditDto { Id = Missing }));
        await Expect([A, O, R], sp => sp.GetRequiredService<CustomerService>().DeleteAsync(Missing));
        await Expect([A, O, R], sp => sp.GetRequiredService<CustomerService>().UploadDocumentAsync(Missing, AttachmentKindValue(), "a.pdf", new MemoryStream([1, 2, 3])));
        await Expect([A, O, R], sp => sp.GetRequiredService<CustomerService>().DeleteDocumentAsync(Missing, Missing));

        // The renter's own profile: only a Customer account has one.
        await Expect([C], sp => sp.GetRequiredService<CustomerSelfService>().GetAsync());
    }

    [Fact]
    public async Task Blacklist_Admin_Operations()
    {
        await Expect([A, O], sp => sp.GetRequiredService<CustomerService>().SetBlacklistAsync(Missing, true, "reason"));
    }

    [Fact]
    public async Task Renter_login_activation_Admin_only()
    {
        await Expect([A], sp => sp.GetRequiredService<CustomerService>().SetAccountActiveAsync(Missing, false));
    }

    [Fact]
    public async Task View_bookings_every_staff_role_renter_own()
    {
        await Expect([A, O, Acc, R], sp => sp.GetRequiredService<BookingService>().ListAsync(new BookingFilterDto()));
        await Expect([A, O, Acc, R], sp => sp.GetRequiredService<BookingService>().GetAsync(Missing));
        await Expect([C], sp => sp.GetRequiredService<BookingService>().MyBookingsAsync());
    }

    [Fact]
    public async Task Bookings_create_edit_confirm_Admin_Operations_Reception()
    {
        await Expect([A, O, R], sp => sp.GetRequiredService<BookingService>().ConfirmAsync(Missing, Stale));
        await Expect([A, O, R], sp => sp.GetRequiredService<BookingService>().ReassignAsync(Missing, Missing, false, Stale));
        await Expect([A, O, R], sp => sp.GetRequiredService<BookingService>().AvailableCarsAsync(DateTime.Today.AddDays(3), DateTime.Today.AddDays(5)));
        await Expect([A, O, R], sp => sp.GetRequiredService<BookingService>().ExtendPaymentDeadlineAsync(Missing, DateTime.Today.AddDays(2), Stale));
        await Expect([A, O, R], sp => sp.GetRequiredService<BookingService>().WaivePaymentDeadlineAsync(Missing, Stale));
    }

    [Fact]
    public async Task Cancel_and_no_show_staff_renter_cancels_own()
    {
        await Expect([A, O, R, C], sp => sp.GetRequiredService<BookingService>().CancelAsync(Missing, "reason", Stale));
        await Expect([A, O, R, C], sp => sp.GetRequiredService<BookingService>().PreviewCancellationAsync(Missing));
        await Expect([A, O, R], sp => sp.GetRequiredService<BookingService>().MarkNoShowAsync(Missing, "reason", Stale));
        await Expect([A, O, R], sp => sp.GetRequiredService<BookingService>().PreviewNoShowAsync(Missing));
    }

    [Fact]
    public async Task Extend_booking_Admin_Operations_Reception()
    {
        await Expect([A, O, R], sp => sp.GetRequiredService<BookingService>().ExtendAsync(Missing, DateTime.Today.AddDays(9), Stale));
    }

    [Fact]
    public async Task Handovers_and_deposit_Admin_Operations_Reception()
    {
        await Expect([A, O, R], sp => sp.GetRequiredService<BookingService>().PickupAsync(Missing, new HandoverPickupDto { Odometer = 1 }, Stale));
        await Expect([A, O, R], sp => sp.GetRequiredService<BookingService>().PreviewReturnAsync(Missing, null));
        await Expect([A, O, R], sp => sp.GetRequiredService<BookingService>().ReturnAsync(Missing, new HandoverReturnDto { Odometer = 1 }, Stale));
        await Expect([A, O, R], sp => sp.GetRequiredService<BookingService>().UploadHandoverPhotoAsync(Missing, "a.jpg", new MemoryStream([1, 2, 3])));

        // Removing a handover photo is Admin only (D56).
        await Expect([A], sp => sp.GetRequiredService<BookingService>().DeleteHandoverPhotoAsync(Missing, Missing));
    }

    [Fact]
    public async Task View_invoices_and_payments_every_staff_role_renter_own()
    {
        await Expect([A, O, Acc, R], sp => sp.GetRequiredService<BillingService>().ListInvoicesAsync(new InvoiceFilterDto()));
        await Expect([A, O, Acc, R], sp => sp.GetRequiredService<BillingService>().GetInvoiceAsync(Missing));
        await Expect([A, O, Acc, R], sp => sp.GetRequiredService<BillingService>().GetBookingBillingAsync(Missing));
        await Expect([C], sp => sp.GetRequiredService<BillingService>().MyInvoicesAsync());
        await Expect([C], sp => sp.GetRequiredService<BillingService>().GetMyInvoiceAsync(Missing));
    }

    [Fact]
    public async Task Record_payments_Admin_Accountant_Reception_cash_only()
    {
        await Expect([A, Acc, R], sp => sp.GetRequiredService<BillingService>()
            .RecordPaymentAsync(Missing, new PaymentRecordDto { Amount = 10m, Method = PaymentMethod.Cash }, Stale));
        // Reception is refused card payments with the specific reason the screen shows.
        await Expect([A, Acc], sp => sp.GetRequiredService<BillingService>()
            .RecordPaymentAsync(Missing, new PaymentRecordDto { Amount = 10m, Method = PaymentMethod.Card }, Stale),
            refusals: [CommonErrors.Forbidden, BillingErrors.MethodNotAllowed]);
    }

    [Fact]
    public async Task Refunds_and_invoice_corrections_Admin_Accountant()
    {
        await Expect([A, Acc], sp => sp.GetRequiredService<BillingService>()
            .RecordRefundAsync(Missing, new RefundRecordDto { Amount = 10m, Method = PaymentMethod.Cash }, Stale));
        await Expect([A, Acc], sp => sp.GetRequiredService<BillingService>()
            .ReissueAsync(Missing, new InvoiceReissueDto { Reason = "reason" }, Stale));
    }

    [Fact]
    public async Task Pay_online_renter_only()
    {
        await Expect([C], sp => sp.GetRequiredService<OnlinePaymentService>().StartAsync(Missing));
    }

    [Fact]
    public async Task Incidents_report_edit_delete_and_files_per_role()
    {
        await Expect([A, O, Acc, R], sp => sp.GetRequiredService<IncidentService>().ListAsync(new IncidentFilterDto()));
        await Expect([A, O, Acc, R], sp => sp.GetRequiredService<IncidentService>().GetAsync(Missing));
        // Report (new incident): Admin, Operations, Reception.
        await Expect([A, O, R], sp => sp.GetRequiredService<IncidentService>()
            .SaveAsync(new IncidentEditDto { CarId = Missing, OccurredLocal = DateTime.Today, Description = "x" }));
        // Edit and status: Admin, Operations.
        await Expect([A, O], sp => sp.GetRequiredService<IncidentService>()
            .SaveAsync(new IncidentEditDto { Id = Missing, CarId = Missing, OccurredLocal = DateTime.Today, Description = "x" }));
        await Expect([A, O], sp => sp.GetRequiredService<IncidentService>().SetStatusAsync(Missing, IncidentStatus.Closed, Stale));
        // Files: added by the reporting roles (Reception only while Open), removed only by Admin.
        await Expect([A, O, R], sp => sp.GetRequiredService<IncidentService>().UploadFileAsync(Missing, "a.pdf", new MemoryStream([1, 2, 3])));
        await Expect([A], sp => sp.GetRequiredService<IncidentService>().DeleteFileAsync(Missing, Missing));
        await Expect([A], sp => sp.GetRequiredService<IncidentService>().DeleteAsync(Missing));
    }

    [Fact]
    public async Task Dashboard_every_staff_role()
    {
        await Expect([A, O, Acc, R], sp => sp.GetRequiredService<DashboardService>().GetAsync());
    }

    [Fact]
    public async Task Reports_per_role()
    {
        var range = new ReportRangeDto(null, null);
        await Expect([A, O, Acc, R], sp => sp.GetRequiredService<ReportService>().BookingsAsync(range));
        await Expect([A, Acc], sp => sp.GetRequiredService<ReportService>().RevenueAsync(range));
        await Expect([A, Acc], sp => sp.GetRequiredService<ReportService>().PaymentsAsync(range));
        await Expect([A, O], sp => sp.GetRequiredService<ReportService>().UtilizationAsync(range));
        await Expect([A, O], sp => sp.GetRequiredService<ReportService>().IncidentsAsync(range));
    }

    [Fact]
    public async Task Notification_templates_outbox_and_retry_Admin_only()
    {
        await Expect([A], sp => sp.GetRequiredService<NotificationTemplateService>().ListAsync());
        await Expect([A], sp => sp.GetRequiredService<NotificationTemplateService>().GetAsync(NotificationTemplateKeys.BookingCreated, "en"));
        await Expect([A], sp => sp.GetRequiredService<NotificationTemplateService>()
            .PreviewAsync(NotificationTemplateKeys.BookingCreated, "en", "Subject", "Body"));
        await Expect([A], sp => sp.GetRequiredService<NotificationTemplateService>()
            .SaveAsync(new NotificationTemplateEditDto { Key = NotificationTemplateKeys.BookingCreated, Language = "en", Subject = "{{Unknown}}", Body = "x" }));
        await Expect([A], sp => sp.GetRequiredService<NotificationAdminService>().ListAsync(new NotificationFilterDto()));
        await Expect([A], sp => sp.GetRequiredService<NotificationAdminService>().CountsAsync());
        await Expect([A], sp => sp.GetRequiredService<NotificationAdminService>().RetryAsync(Missing, Stale));
    }

    // ---------- helpers ----------

    private static AttachmentKind AttachmentKindValue() => AttachmentKind.License;

    /// <summary>
    /// Calls <paramref name="call"/> as each role's demo account: Forbidden for the roles not in
    /// <paramref name="allowed"/>, anything else for the allowed ones. A call that would change data for an allowed
    /// role (<paramref name="mutates"/>) is only run for the refused roles.
    /// </summary>
    private async Task Expect<T>(string[] allowed, Func<IServiceProvider, Task<T>> call, bool mutates = false, string[]? refusals = null)
        where T : Result
    {
        refusals ??= [CommonErrors.Forbidden];
        foreach (var role in AppRoles.All)
        {
            var isAllowed = allowed.Contains(role);
            if (isAllowed && mutates)
            {
                continue;
            }

            _core.CurrentUser.ActAs(await DemoUserIdAsync(role), [role]);
            await using var scope = _core.CreateScope();
            var result = await call(scope.ServiceProvider);
            var forbidden = result.Errors.Any(e => refusals.Contains(e.Code));
            Assert.True(isAllowed != forbidden,
                $"{role}: expected {(isAllowed ? "allowed" : "Forbidden")}, got {(result.IsSuccess ? "success" : string.Join(", ", result.Errors.Select(e => e.Code)))}");
        }
    }

    private async Task<T> AsAdminAsync<T>(Func<IServiceProvider, Task<Result<T>>> call)
    {
        _core.CurrentUser.ActAs(await DemoUserIdAsync(A), [A]);
        await using var scope = _core.CreateScope();
        return (await call(scope.ServiceProvider)).Value;
    }

    private readonly Dictionary<string, int> _userIds = [];

    private async Task<int> DemoUserIdAsync(string role)
    {
        if (!_userIds.TryGetValue(role, out var id))
        {
            await using var scope = _core.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            id = (await users.FindByEmailAsync($"demo-{role.ToLowerInvariant()}@example.com"))!.Id;
            _userIds[role] = id;
        }

        return id;
    }
}
