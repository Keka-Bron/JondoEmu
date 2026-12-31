using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Jondo.Unity.Launcher.Network;
using Jondo.Unity.Launcher.UI;
using Xunit;
using static Jondo.Unity.Tests.Launcher.AccountServicesClientTests;

namespace Jondo.Unity.Tests.Launcher;

public sealed class AccountServicesWindowTests
{
    private static readonly AccountServicesAccount Account = new(188941101, "Service fixture #188941101", "synthetic-service-session");
    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(control => control.Name == name);

    private sealed class ServiceFixture : IAccountServicesClient
    {
        internal AccountServicesState CurrentState = State();
        internal Func<Task<AccountServicesState>>? ReadState;
        internal int QuoteCount;
        internal readonly List<AccountServiceRequest> Requests = [];
        internal readonly List<AccountServiceQuote> Purchases = [];
        internal bool LoseFirstPurchaseResponse;
        internal bool HoldPayment;
        internal TaskCompletionSource<AccountServiceReceipt> FinishPayment = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<AccountServicesState> StateAsync() => ReadState?.Invoke() ?? Task.FromResult(CurrentState);
        public Task<AccountServiceQuote> QuoteAsync(AccountServiceRequest request)
        {
            QuoteCount++;
            Requests.Add(request);
            return Task.FromResult(Quote(request.Kind, request.Currency) with {
                Nickname = request.Kind == "nickname" ? request.Nickname : null,
                DeletedCharacterId = request.DeletedCharacterId,
                RestoredName = request.Kind == "restoreCharacter" ? request.RestoredName ?? "Serviceold" : null,
            });
        }
        public Task<AccountServiceReceipt> PurchaseAsync(AccountServiceQuote quote)
        {
            Purchases.Add(quote);
            if (HoldPayment) return FinishPayment.Task;
            if (LoseFirstPurchaseResponse && Purchases.Count == 1)
                return Task.FromException<AccountServiceReceipt>(new AccountServicesException("connection_failed", true));
            CurrentState = quote.Kind == "nickname"
                ? CurrentState with { Nickname = quote.Nickname!, NicknameAvailableAt = DateTimeOffset.UtcNow.AddDays(30) }
                : CurrentState with { DeletedCharacters = [], CharacterCount = CurrentState.CharacterCount + 1 };
            return Task.FromResult(Receipt(quote));
        }
    }

    private sealed class GiftFixture : IShopGiftCodeClient
    {
        internal readonly List<string> Used = new();
        internal TaskCompletionSource<ShopGiftCodeDelivery>? Hold;
        public Task<ShopGiftCodeDelivery> RedeemAsync(string code)
        {
            Used.Add(code);
            return Hold?.Task ?? Task.FromResult(new ShopGiftCodeDelivery(123, "Cadeau de test", 1523, 2, false));
        }
    }

    [AvaloniaFact]
    public async Task Gift_code_is_redeemed_for_selected_account_once_and_shown_in_gifts()
    {
        var services = new ServiceFixture();
        var gifts = new GiftFixture();
        var window = new AccountServicesWindow(Language.Fr, [Account], _ => services, _ => gifts);
        window.Show();
        await window.PendingOperation;
        try
        {
            var code = Named<TextBox>(window, "AccountGiftCode");
            code.Text = "DIF-123456";
            Dispatcher.UIThread.RunJobs();
            Assert.True(Named<Button>(window, "RedeemAccountGiftCode").IsEnabled);
            await window.RedeemGiftAsync();
            Assert.Equal(new[] { "DIF-123456" }, gifts.Used);
            Assert.Equal("", code.Text);
            Assert.Contains("Cadeau de test", Named<TextBlock>(window, "AccountGiftStatus").Text);
            Assert.Contains("Cadeaux", Named<TextBlock>(window, "AccountGiftStatus").Text);
            Assert.True(window.Changed);
            Assert.Null(window.LastReceipt);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Gift_code_double_submit_is_blocked_during_network_request()
    {
        var services = new ServiceFixture();
        var gifts = new GiftFixture { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var window = new AccountServicesWindow(Language.Fr, [Account], _ => services, _ => gifts);
        window.Show();
        await window.PendingOperation;
        try
        {
            Named<TextBox>(window, "AccountGiftCode").Text = "DIF-SAFE";
            var first = window.RedeemGiftAsync();
            Assert.False(Named<Button>(window, "RedeemAccountGiftCode").IsEnabled);
            await window.RedeemGiftAsync();
            Assert.Single(gifts.Used);
            gifts.Hold.SetResult(new ShopGiftCodeDelivery(124, "Limited reward", 1523, 1, true));
            await first;
            Assert.Contains("déjà activé", Named<TextBlock>(window, "AccountGiftStatus").Text);
        }
        finally { window.Close(); }
    }

    private static async Task<AccountServicesWindow> Open(ServiceFixture fixture, Language language = Language.Fr)
    {
        var window = new AccountServicesWindow(language, [Account], _ => fixture);
        window.Show();
        await window.PendingOperation;
        return window;
    }
    private static void ChangeName(AccountServicesWindow window, string name)
    {
        Named<TextBox>(window, "ServiceNickname").Text = name;
        Dispatcher.UIThread.RunJobs();
    }
    private static void Click(AccountServicesWindow window, string name)
        => Named<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public async Task Reviewing_is_free_and_the_explicit_confirmation_is_required_to_pay()
    {
        var fixture = new ServiceFixture();
        var window = await Open(fixture);
        try
        {
            ChangeName(window, "After");
            Click(window, "ReviewAccountService");
            await window.PendingOperation;
            Assert.Empty(fixture.Purchases);
            Assert.True(Named<Border>(window, "AccountServiceQuote").IsVisible);
            Assert.Contains("500 JC", Named<TextBlock>(window, "ServiceConfirmation").Text);
            Assert.Contains("Servicepayer", Named<TextBlock>(window, "ServiceConfirmation").Text);
            Assert.Equal(188941102, fixture.Requests.Single().ExpectedActiveCharacterId);
            Assert.Contains(Account.DisplayName, Named<TextBlock>(window, "ServiceConfirmation").Text);
            Assert.False(Named<ComboBox>(window, "ServiceAccount").IsEnabled);
            int changed = 0;
            window.NicknameChanged += (id, nickname) => { Assert.Equal(Account.AccountId, id); Assert.Equal("After", nickname); changed++; };
            Click(window, "ConfirmAccountService");
            await window.PendingOperation;
            Assert.Single(fixture.Purchases);
            Assert.Equal(1, changed);
            Assert.True(window.Changed);
            Assert.NotNull(window.LastReceipt);
            Assert.Contains("Service appliqué", Named<TextBlock>(window, "ServiceStatus").Text);
            Assert.False(Named<Button>(window, "ReviewAccountService").IsEnabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Editing_invalidates_the_old_quote_and_never_pays_for_the_old_target()
    {
        var fixture = new ServiceFixture();
        var window = await Open(fixture);
        try
        {
            ChangeName(window, "First");
            await window.ReviewAsync();
            Click(window, "EditAccountService");
            ChangeName(window, "Second");
            Assert.False(Named<Button>(window, "ConfirmAccountService").IsVisible);
            await window.PurchaseAsync();
            Assert.Empty(fixture.Purchases);
            await window.ReviewAsync();
            await window.PurchaseAsync();
            Assert.Equal(2, fixture.QuoteCount);
            Assert.Equal("Second", Assert.Single(fixture.Purchases).Nickname);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Lost_payment_response_retries_the_same_quote_and_disables_new_purchases()
    {
        var fixture = new ServiceFixture { LoseFirstPurchaseResponse = true };
        var window = await Open(fixture);
        try
        {
            ChangeName(window, "After");
            await window.ReviewAsync();
            await window.PurchaseAsync();
            Assert.Null(window.LastReceipt);
            Assert.False(window.Changed);
            Assert.False(Named<Button>(window, "RefreshAccountServices").IsEnabled);
            Assert.False(Named<Button>(window, "EditAccountService").IsEnabled);
            Assert.False(Named<TextBox>(window, "ServiceNickname").IsEnabled);
            Assert.Equal("VÉRIFIER CET ACHAT", Named<Button>(window, "ConfirmAccountService").Content);
            await window.ReviewAsync();
            await window.PurchaseAsync();
            Assert.Equal(1, fixture.QuoteCount);
            Assert.Equal(2, fixture.Purchases.Count);
            Assert.Same(fixture.Purchases[0], fixture.Purchases[1]);
            Assert.NotNull(window.LastReceipt);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task A_double_click_while_payment_is_pending_cannot_submit_twice()
    {
        var fixture = new ServiceFixture { HoldPayment = true };
        var window = await Open(fixture);
        Task? purchasing = null;
        try
        {
            ChangeName(window, "After");
            await window.ReviewAsync();
            purchasing = window.PurchaseAsync();
            await window.PurchaseAsync();
            Assert.Single(fixture.Purchases);
            Assert.False(Named<Button>(window, "ConfirmAccountService").IsEnabled);
        }
        finally
        {
            fixture.FinishPayment.TrySetResult(Receipt(fixture.Purchases.Single()));
            if (purchasing is not null) await purchasing;
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Offline_account_can_use_ogrines_but_not_character_coins()
    {
        var fixture = new ServiceFixture { CurrentState = State(active: false) };
        var window = await Open(fixture);
        try
        {
            Assert.Single(Named<ComboBox>(window, "ServiceCurrency").Items);
            Assert.Contains("Ogrines", Named<ComboBox>(window, "ServiceCurrency").SelectedItem!.ToString());
            ChangeName(window, "After");
            await window.ReviewAsync();
            Assert.Equal("OGR", fixture.Requests.Single().Currency);
            Assert.Contains("personnage", Named<TextBlock>(window, "ServicePayer").Text);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Selecting_ogrines_with_an_active_character_shows_an_account_charge_only()
    {
        var fixture = new ServiceFixture();
        var window = await Open(fixture);
        try
        {
            Named<ComboBox>(window, "ServiceCurrency").SelectedIndex = 1;
            Assert.Equal("Ogrines pr\u00e9lev\u00e9es sur ce compte.", Named<TextBlock>(window, "ServicePayer").Text);
            ChangeName(window, "After");
            await window.ReviewAsync();
            Assert.Equal("OGR", fixture.Requests.Single().Currency);
            Assert.Null(fixture.Requests.Single().ExpectedActiveCharacterId);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Restoration_requires_an_owned_archive_and_a_free_replacement_name_on_collision()
    {
        var fixture = new ServiceFixture { CurrentState = State(deleted: [
            new(188941103, "Serviceold", 200, 11, 0, 1, DateTimeOffset.UtcNow.AddDays(-1), true, true, null)
        ]) };
        var window = await Open(fixture);
        try
        {
            Named<ComboBox>(window, "ServiceKind").SelectedIndex = 1;
            Assert.True(Named<TextBox>(window, "RestoredCharacterName").IsEffectivelyVisible);
            Assert.False(Named<Button>(window, "ReviewAccountService").IsEnabled);
            Named<TextBox>(window, "RestoredCharacterName").Text = "Servicenew";
            Dispatcher.UIThread.RunJobs();
            await window.ReviewAsync();
            var request = Assert.Single(fixture.Requests);
            Assert.Equal(188941103, request.DeletedCharacterId);
            Assert.Equal("Servicenew", request.RestoredName);
            Assert.Equal("OGR", request.Currency);
            Assert.Contains("5", Named<TextBlock>(window, "ServiceConfirmation").Text);
            await window.PurchaseAsync();
            Assert.Equal(188941103, window.LastReceipt!.RestoredCharacterId);
            Assert.Empty(Named<ComboBox>(window, "DeletedCharacter").Items);
            Assert.False(Named<Button>(window, "ReviewAccountService").IsEnabled);
            Assert.Contains("Aucun personnage", Named<TextBlock>(window, "ServiceAvailability").Text);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Closing_ignores_late_state_without_populating_another_account()
    {
        var finish = new TaskCompletionSource<AccountServicesState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fixture = new ServiceFixture { ReadState = () => finish.Task };
        var window = new AccountServicesWindow(Language.Fr, [Account], _ => fixture);
        window.Show();
        var loading = window.PendingOperation;
        window.Close();
        finish.SetResult(State());
        await loading;
        Assert.Empty(Named<ComboBox>(window, "ServiceKind").Items);
        Assert.False(window.Changed);
    }

    [AvaloniaTheory]
    [InlineData(Language.Fr)]
    [InlineData(Language.En)]
    [InlineData(Language.Es)]
    [InlineData(Language.Pt)]
    [InlineData(Language.Ru)]
    public async Task The_production_theme_renders_the_confirmation_and_actions_at_the_minimum_size(Language language)
    {
        var fixture = new ServiceFixture();
        var window = new AccountServicesWindow(language, [Account], _ => fixture)
            { Width = 520, Height = 560 };
        window.Show();
        await window.PendingOperation;
        try
        {
            ChangeName(window, "After");
            await window.ReviewAsync();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            Assert.Equal(520, frame!.PixelSize.Width);
            Assert.Equal(560, frame.PixelSize.Height);
            var confirm = Named<Button>(window, "ConfirmAccountService");
            Assert.True(confirm.IsEffectivelyVisible);
            Assert.True(confirm.Bounds.Width > 80);
            var point = confirm.TranslatePoint(default, window);
            Assert.NotNull(point);
            Assert.True(point!.Value.Y >= 0 && point.Value.Y + confirm.Bounds.Height <= window.ClientSize.Height + 1);
            string? directory = Environment.GetEnvironmentVariable("JONDO_ACCOUNT_SERVICES_SHOTS");
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
                frame!.Save(Path.Combine(directory, "account-services-" + language + ".png"));
            }
        }
        finally { window.Close(); }
    }
}
