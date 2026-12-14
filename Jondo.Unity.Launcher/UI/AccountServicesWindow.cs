using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Jondo.Unity.Launcher.Network;

namespace Jondo.Unity.Launcher.UI;

internal sealed class AccountServicesWindow : Window
{
    private sealed record ServiceChoice(AccountServiceOffer Offer, string Label)
    {
        public override string ToString() => Label;
    }
    private sealed record PriceChoice(AccountServicePrice Price, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly AccountServicesTexts _text;
    private readonly Func<AccountServicesAccount, IAccountServicesClient> _factory;
    private readonly ComboBox _accounts = new() { Name = "ServiceAccount", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _services = new() { Name = "ServiceKind", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _currencies = new() { Name = "ServiceCurrency", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _deleted = new() { Name = "DeletedCharacter", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _nickname = new() { Name = "ServiceNickname", MaxLength = 32 };
    private readonly TextBox _restoredName = new() { Name = "RestoredCharacterName", MaxLength = 32 };
    private readonly TextBox _giftCode = new() { Name = "AccountGiftCode", MaxLength = 90 };
    private readonly TextBlock _giftStatus = Paragraph("AccountGiftStatus");
    private readonly TextBlock _balance = Paragraph("ServiceBalance");
    private readonly TextBlock _help = Paragraph("ServiceHelp");
    private readonly TextBlock _availability = Paragraph("ServiceAvailability");
    private readonly TextBlock _payer = Paragraph("ServicePayer");
    private readonly TextBlock _status = Paragraph("ServiceStatus");
    private readonly TextBlock _confirmation = Paragraph("ServiceConfirmation");
    private readonly StackPanel _nicknameField;
    private readonly StackPanel _deletedField;
    private readonly StackPanel _restoredNameField;
    private readonly Border _confirmationBox;
    private readonly Button _review;
    private readonly Button _confirm;
    private readonly Button _back;
    private readonly Button _refresh;
    private readonly Button _redeemGift;
    private readonly Func<AccountServicesAccount, IShopGiftCodeClient> _giftFactory;
    private IShopGiftCodeClient? _giftClient;
    private readonly DispatcherTimer _expiry = new() { Interval = TimeSpan.FromSeconds(1) };
    private AccountServicesState? _state;
    private IAccountServicesClient? _client;
    private AccountServiceQuote? _quote;
    private int _generation;
    private int _inputRevision;
    private bool _busy;
    private bool _uncertain;
    private bool _updating;
    private bool _opened;
    private bool _closed;

    internal Task PendingOperation { get; private set; } = Task.CompletedTask;
    internal AccountServiceReceipt? LastReceipt { get; private set; }
    internal event Action<long, string>? NicknameChanged;
    internal bool Changed { get; private set; }

    internal AccountServicesWindow(Language language, IReadOnlyList<AccountServicesAccount> accounts,
        Func<AccountServicesAccount, IAccountServicesClient>? factory = null,
        Func<AccountServicesAccount, IShopGiftCodeClient>? giftFactory = null)
    {
        _text = new(language);
        _factory = factory ?? (account => new AccountServicesClient(account));
        _giftFactory = giftFactory ?? (account => new ShopGiftCodeClient(account));
        Title = _text.Title;
        Width = 680;
        Height = 740;
        MinWidth = 520;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(LauncherSkin.SurfaceRaised);
        FontFamily = LauncherSkin.Ui;
        FontSize = 13;

        _accounts.ItemsSource = accounts.ToArray();
        if (accounts.Count > 0) _accounts.SelectedIndex = 0;
        _nicknameField = Field(_text.Nickname, _nickname);
        _deletedField = Field(_text.Deleted, _deleted);
        _restoredNameField = Field(_text.RestoredName, _restoredName);
        _restoredNameField.Children.Add(Paragraph(null, _text.RenameHelp));

        _review = Button("ReviewAccountService", _text.Review, "launcher", "green");
        _confirm = Button("ConfirmAccountService", _text.Confirm, "launcher", "green");
        _back = Button("EditAccountService", _text.Back, "secondary");
        _refresh = Button("RefreshAccountServices", _text.Refresh, "ghost");
        _redeemGift = Button("RedeemAccountGiftCode", _text.RedeemGift, "launcher", "green");
        var close = Button("CloseAccountServices", _text.Close, "secondary");
        _confirmationBox = new Border
        {
            Name = "AccountServiceQuote",
            Background = new SolidColorBrush(LauncherSkin.Gold, 0.10),
            BorderBrush = new SolidColorBrush(LauncherSkin.Gold, 0.35),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14),
            Child = _confirmation,
        };
        var heading = new StackPanel
        {
            Spacing = 14,
            Children = {
                new TextBlock { Text = _text.Title, FontFamily = LauncherSkin.Title, FontSize = 23,
                    Foreground = new SolidColorBrush(LauncherSkin.Gold) },
                Field(_text.Account, _accounts),
            },
        };
        var form = new StackPanel
        {
            Spacing = 15,
            Margin = new Thickness(0, 20, 0, 18),
            Children = {
                _balance, Field(_text.Service, _services), _help, _nicknameField, _deletedField,
                _restoredNameField, _availability, Field(_text.Currency, _currencies), _payer,
                Field(_text.GiftCode, _giftCode), _redeemGift, _giftStatus,
            },
        };
        var actions = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { _refresh, _back, _review, _confirm, close },
        };
        var footer = new StackPanel { Spacing = 14, Children = { _confirmationBox, _status, actions } };
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(24) };
        Grid.SetRow(heading, 0);
        var scroll = new ScrollViewer { Name = "AccountServiceScroll", Content = form,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1);
        Grid.SetRow(footer, 2);
        layout.Children.Add(heading);
        layout.Children.Add(scroll);
        layout.Children.Add(footer);
        Content = layout;

        _accounts.SelectionChanged += (_, _) =>
        {
            if (!_opened || _updating || _busy || _uncertain) return;
            _generation++;
            _state = null;
            _client = null;
            _giftClient = null;
            _giftCode.Text = "";
            _giftStatus.Text = "";
            LastReceipt = null;
            InvalidateQuote();
            Track(RefreshAsync);
        };
        _services.SelectionChanged += (_, _) =>
        {
            if (_updating) return;
            InvalidateQuote();
            ApplyService();
        };
        _deleted.SelectionChanged += (_, _) =>
        {
            if (_updating) return;
            _restoredName.Text = "";
            InvalidateQuote();
            UpdateSelection();
        };
        _currencies.SelectionChanged += (_, _) =>
        {
            if (_updating) return;
            InvalidateQuote();
            UpdateSelection();
        };
        _nickname.TextChanged += (_, _) => { if (!_updating) InvalidateQuote(); };
        _restoredName.TextChanged += (_, _) => { if (!_updating) InvalidateQuote(); };
        _review.Click += (_, _) => Track(ReviewAsync);
        _confirm.Click += (_, _) => Track(PurchaseAsync);
        _refresh.Click += (_, _) => Track(RefreshAsync);
        _giftCode.TextChanged += (_, _) => UpdateControls();
        _redeemGift.Click += (_, _) => Track(RedeemGiftAsync);
        _back.Click += (_, _) => { if (!_busy && !_uncertain) { InvalidateQuote(); SetStatus(""); } };
        close.Click += (_, _) => Close();
        _expiry.Tick += (_, _) =>
        {
            if (_quote is not null && !_busy && !_uncertain && _quote.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                InvalidateQuote();
                SetStatus(_text.Error("quote_expired"), error: true);
            }
            else UpdateControls();
        };
        UpdateControls();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        _opened = true;
        _expiry.Start();
        Track(RefreshAsync);
    }
    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _generation++;
        _expiry.Stop();
        base.OnClosed(e);
    }
    private void Track(Func<Task> action) => PendingOperation = action();

    internal async Task RefreshAsync()
    {
        if (_busy || _uncertain || _closed) return;
        var account = _accounts.SelectedItem as AccountServicesAccount;
        if (account is null) { SetStatus(_text.NoAccounts); UpdateControls(); return; }
        int generation = _generation;
        bool alreadyApplied = LastReceipt is not null;
        _state = null;
        InvalidateQuote();
        _busy = true;
        SetStatus(_text.Loading);
        UpdateControls();
        try
        {
            _client ??= _factory(account);
            var client = _client;
            var state = await client.StateAsync();
            if (!Current(generation, client) || state.AccountId != account.AccountId)
            {
                if (!_closed && generation == _generation) throw new AccountServicesException("account_mismatch");
                return;
            }
            string? previous = (_services.SelectedItem as ServiceChoice)?.Offer.Kind;
            _state = state;
            _updating = true;
            try
            {
                _balance.Text = _text.Balance(state.JondoCoins, state.Ogrines) + "\n"
                    + state.Nickname + "#" + state.Tag + " · " + _text.Slots(state.CharacterCount, state.CharacterLimit);
                var choices = state.Offers.Select(o => new ServiceChoice(o, _text.Name(o.Kind))).ToArray();
                _services.ItemsSource = choices;
                _services.SelectedItem = choices.FirstOrDefault(o => o.Offer.Kind == previous) ?? choices.FirstOrDefault();
                _deleted.ItemsSource = state.DeletedCharacters;
                _deleted.SelectedItem = state.DeletedCharacters.FirstOrDefault(x => x.Eligible) ?? state.DeletedCharacters.FirstOrDefault();
            }
            finally { _updating = false; }
            ApplyService();
            SetStatus(alreadyApplied ? SuccessMessage(LastReceipt!) : "");
        }
        catch (AccountServicesException ex)
        {
            if (!_closed && generation == _generation)
                SetStatus(alreadyApplied ? _text.StateFailedAfterSuccess : _text.Error(ex.Code), error: !alreadyApplied);
        }
        catch
        {
            if (!_closed && generation == _generation)
                SetStatus(alreadyApplied ? _text.StateFailedAfterSuccess : _text.Error("connection_failed"), error: !alreadyApplied);
        }
        finally
        {
            if (!_closed && generation == _generation) { _busy = false; UpdateControls(); }
        }
    }

    private void ApplyService()
    {
        var choice = _services.SelectedItem as ServiceChoice;
        _updating = true;
        try
        {
            var prices = choice?.Offer.Prices
                .Where(p => p.Currency != "JC" || _state?.ActiveCharacterId is > 0)
                .Select(p => new PriceChoice(p, _text.Money(p.Currency, p.Amount))).ToArray() ?? [];
            _currencies.ItemsSource = prices;
            _currencies.SelectedItem = prices.FirstOrDefault();
        }
        finally { _updating = false; }
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        bool nickname = (_services.SelectedItem as ServiceChoice)?.Offer.Kind == "nickname";
        var deleted = _deleted.SelectedItem as RestorableCharacter;
        _nicknameField.IsVisible = nickname;
        _deletedField.IsVisible = !nickname;
        _restoredNameField.IsVisible = !nickname && deleted?.NeedsRename == true;
        _help.Text = nickname ? _text.NicknameHelp : _text.RestoreHelp;
        _availability.Text = nickname
            ? (_state?.NicknameAvailableAt is { } next ? _text.Available(next) : "")
            : deleted is null ? _text.NoDeleted
            : !deleted.Eligible ? _text.Error(deleted.Reason ?? "restoration_unavailable") : "";
        if (!nickname && _state?.DeletedCharactersTruncated == true)
            _availability.Text = string.Join("\n", new[] { _availability.Text, _text.TruncatedArchives }
                .Where(value => !string.IsNullOrEmpty(value)));
        bool payingCoins = (_currencies.SelectedItem as PriceChoice)?.Price.Currency == "JC";
        bool offersCoins = (_services.SelectedItem as ServiceChoice)?.Offer.Prices.Any(p => p.Currency == "JC") == true;
        _payer.Text = payingCoins ? _text.Payer(_state?.ActiveCharacterName ?? "")
            : _text.OgrinePayer + (_state?.ActiveCharacterId is not > 0 && offersCoins ? "\n" + _text.NeedActive : "");
        UpdateControls();
    }

    internal async Task ReviewAsync()
    {
        if (_busy || _closed || _uncertain || !CanReview() || _client is null) return;
        var client = _client;
        int generation = _generation, revision = _inputRevision;
        var service = (ServiceChoice)_services.SelectedItem!;
        var currency = ((PriceChoice)_currencies.SelectedItem!).Price.Currency;
        var deleted = _deleted.SelectedItem as RestorableCharacter;
        var request = service.Offer.Kind == "nickname"
            ? new AccountServiceRequest("nickname", currency, Nickname: _nickname.Text?.Trim(),
                ExpectedActiveCharacterId: currency == "JC" ? _state?.ActiveCharacterId : null)
            : new AccountServiceRequest("restoreCharacter", currency, DeletedCharacterId: deleted!.Id,
                RestoredName: deleted.NeedsRename ? _restoredName.Text?.Trim() : null);
        _busy = true;
        SetStatus(_text.Loading);
        UpdateControls();
        try
        {
            var quote = await client.QuoteAsync(request);
            if (!Current(generation, client) || revision != _inputRevision) return;
            _quote = quote;
            _confirmation.Text = (_accounts.SelectedItem as AccountServicesAccount)?.DisplayName + "\n\n"
                + quote.Summary + "\n\n"
                + (quote.Currency == "JC" ? _text.Payer(quote.PayerCharacterName ?? "") + "\n" : "")
                + _text.Total(quote.Currency, quote.Amount)
                + "\n" + _text.ValidUntil(quote.ExpiresAt);
            SetStatus("");
        }
        catch (AccountServicesException ex) { if (Current(generation, client)) SetStatus(_text.Error(ex.Code), error: true); }
        catch { if (Current(generation, client)) SetStatus(_text.Error("connection_failed"), error: true); }
        finally { if (Current(generation, client)) { _busy = false; UpdateControls(); } }
    }

    internal async Task PurchaseAsync()
    {
        if (_busy || _closed || _client is null || _quote is null) return;
        var client = _client;
        var quote = _quote;
        int generation = _generation;
        if (!_uncertain && quote.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            InvalidateQuote();
            SetStatus(_text.Error("quote_expired"), error: true);
            return;
        }
        _busy = true;
        SetStatus(_text.Applying);
        UpdateControls();
        bool applied = false;
        try
        {
            var receipt = await client.PurchaseAsync(quote);
            if (!Current(generation, client)) return;
            LastReceipt = receipt;
            Changed = true;
            _uncertain = false;
            InvalidateQuote();
            if (receipt.Kind == "nickname" && receipt.Nickname is not null && _state is not null)
            {
                // Updating a cached launcher label must not turn a confirmed receipt into an uncertain purchase.
                try { NicknameChanged?.Invoke(_state.AccountId, receipt.Nickname); } catch { }
            }
            SetStatus(SuccessMessage(receipt));
            applied = true;
        }
        catch (AccountServicesException ex)
        {
            if (!Current(generation, client)) return;
            _uncertain = ex.Uncertain;
            if (!_uncertain) InvalidateQuote();
            SetStatus(_uncertain ? _text.Uncertain : _text.Error(ex.Code), error: true);
        }
        catch
        {
            if (Current(generation, client))
            {
                _uncertain = true;
                SetStatus(_text.Uncertain, error: true);
            }
        }
        finally
        {
            if (Current(generation, client)) { _busy = false; UpdateControls(); }
        }
        if (applied && Current(generation, client)) await RefreshAsync();
    }

    internal async Task RedeemGiftAsync()
    {
        if (_busy || _closed || _uncertain || _quote is not null
            || _accounts.SelectedItem is not AccountServicesAccount account
            || string.IsNullOrWhiteSpace(_giftCode.Text))
            return;
        var client = _giftClient ??= _giftFactory(account);
        int generation = _generation;
        string code = _giftCode.Text.Trim();
        _busy = true;
        _giftStatus.Text = _text.RedeemingGift;
        _giftStatus.Foreground = new SolidColorBrush(LauncherSkin.TextSecondary);
        UpdateControls();
        try
        {
            var result = await client.RedeemAsync(code);
            if (_closed || generation != _generation || !ReferenceEquals(client, _giftClient)) return;
            Changed = true;
            _giftCode.Text = "";
            _giftStatus.Text = _text.GiftDelivered(result.Title, result.Replayed);
            _giftStatus.Foreground = new SolidColorBrush(LauncherSkin.TextSecondary);
        }
        catch (ShopGiftCodeException ex)
        {
            if (!_closed && generation == _generation && ReferenceEquals(client, _giftClient))
            {
                _giftStatus.Text = _text.Error(ex.Code);
                _giftStatus.Foreground = new SolidColorBrush(LauncherSkin.Danger);
            }
        }
        catch
        {
            if (!_closed && generation == _generation && ReferenceEquals(client, _giftClient))
            {
                _giftStatus.Text = _text.Error("connection_failed");
                _giftStatus.Foreground = new SolidColorBrush(LauncherSkin.Danger);
            }
        }
        finally
        {
            if (!_closed && generation == _generation && ReferenceEquals(client, _giftClient))
            {
                _busy = false;
                UpdateControls();
            }
        }
    }

    private string SuccessMessage(AccountServiceReceipt receipt) =>
        _text.Applied + " " + receipt.Summary + (receipt.Kind == "nickname" ? "\n" + _text.Reconnect : "");

    private bool Current(int generation, IAccountServicesClient client) =>
        !_closed && generation == _generation && ReferenceEquals(client, _client);
    private bool CanReview()
    {
        if (_state is null || _services.SelectedItem is not ServiceChoice service
            || _currencies.SelectedItem is not PriceChoice) return false;
        if (service.Offer.Kind == "nickname")
            return !string.IsNullOrWhiteSpace(_nickname.Text)
                && (_state.NicknameAvailableAt is null || _state.NicknameAvailableAt <= DateTimeOffset.UtcNow);
        return _deleted.SelectedItem is RestorableCharacter { Eligible: true } deleted
            && (!deleted.NeedsRename || !string.IsNullOrWhiteSpace(_restoredName.Text));
    }
    private void InvalidateQuote()
    {
        if (_uncertain) return;
        _inputRevision++;
        _quote = null;
        UpdateControls();
    }
    private void UpdateControls()
    {
        bool editable = !_busy && !_uncertain && _quote is null && !_closed;
        _accounts.IsEnabled = editable;
        _services.IsEnabled = editable && _state is not null;
        _currencies.IsEnabled = editable && _state is not null;
        _nickname.IsEnabled = editable;
        _deleted.IsEnabled = editable;
        _restoredName.IsEnabled = editable;
        _review.IsVisible = _quote is null;
        _review.IsEnabled = editable && CanReview();
        _confirm.IsVisible = _quote is not null;
        _confirm.Content = _uncertain ? _text.Retry : _text.Confirm;
        _confirm.IsEnabled = !_busy && !_closed && _quote is not null
            && (_uncertain || _quote.ExpiresAt > DateTimeOffset.UtcNow);
        _back.IsVisible = _quote is not null;
        _back.IsEnabled = !_busy && !_uncertain;
        _refresh.IsEnabled = !_busy && !_uncertain;
        _giftCode.IsEnabled = editable;
        _redeemGift.IsEnabled = editable && !string.IsNullOrWhiteSpace(_giftCode.Text);
        _confirmationBox.IsVisible = _quote is not null;
    }
    private void SetStatus(string message, bool error = false)
    {
        if (_closed) return;
        _status.Text = message;
        _status.IsVisible = message.Length > 0;
        _status.Foreground = new SolidColorBrush(error ? LauncherSkin.Danger : LauncherSkin.TextSecondary);
    }
    private static TextBlock Paragraph(string? name, string? text = null) => new()
    {
        Name = name, Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13,
        Foreground = new SolidColorBrush(LauncherSkin.TextSecondary),
    };
    private static StackPanel Field(string title, Control control) => new()
    {
        Spacing = 6,
        Children = { new TextBlock { Text = title, FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(LauncherSkin.CardText) }, control },
    };
    private static Button Button(string name, string text, params string[] classes)
    {
        var button = new Button { Name = name, Content = text, MinHeight = 38, MinWidth = 88,
            Padding = new Thickness(12, 0), Margin = new Thickness(5, 4, 0, 0) };
        foreach (string cls in classes) button.Classes.Add(cls);
        return button;
    }
}
