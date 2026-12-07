using System.Net.Http.Json;
using System.Text.Json;
using Il2CppCore.UILogic.Components;
using Il2CppCore.UILogic.Components.Figma;
using Il2CppCore.UILogic.Admin;
using Il2CppInterop.Runtime;
using Jondo.Unity.ServerMods;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

[assembly: MelonInfo(typeof(Jondo.BotManager.BotManagerOverlay), "Jondo BotManager", "0.1.1", "Jondo")]

namespace Jondo.BotManager;

public sealed class BotManagerOverlay : MelonMod
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private static readonly Color Accent = new(0.77f, 0.86f, 0.46f);
    private readonly string _token = Environment.GetEnvironmentVariable("JONDO_PLAYER_TOKEN") ?? "";
    private readonly bool _administrator = int.TryParse(Environment.GetEnvironmentVariable("JONDO_ACCOUNT_ROLE"), out int role) && role >= 5;
    private WindowFigma? _window;
    private Label? _summary;
    private Label? _status;
    private DofusTextField? _target;
    private ScrollView? _list;
    private VisualElement? _controls;
    private Task<Reply>? _pending;
    private (string Action, int? Value)? _queued;
    private BotPopulationSnapshot? _snapshot;
    private float _nextPoll;
    private float _confirmStopUntil = -1;

    public override void OnUpdate()
    {
        if (!_administrator) return;
        if (Input.GetKeyDown(KeyCode.F9))
        {
            if (_window is null) Open();
            else Close();
        }
        if (_window is not null && _window.panel is null) Close();

        if (_pending?.IsCompleted == true)
        {
            var reply = _pending.GetAwaiter().GetResult();
            _pending = null;
            if (_window is not null)
            {
                if (reply.Snapshot is { } snapshot)
                {
                    if (_snapshot is null || snapshot.Target != _snapshot.Target) _target!.text = snapshot.Target.ToString();
                    if (_snapshot is null || snapshot.Stopped != _snapshot.Stopped || !snapshot.Bots.SequenceEqual(_snapshot.Bots))
                        Render(snapshot);
                    _snapshot = snapshot;
                    _summary!.text = $"Humains : {snapshot.Humans}  ·  Bots en jeu : {snapshot.Bots.Count(bot => bot.Map.HasValue)}"
                        + $"  ·  Cible : {(snapshot.Stopped ? 0 : snapshot.Target)}/{snapshot.Limit}";
                    if (reply.Action != "status" || _status!.text.StartsWith("Connexion", StringComparison.Ordinal))
                        _status!.text = reply.Action == "status" ? "" : "Consigne enregistrée. La population converge progressivement.";
                }
                else
                {
                    _snapshot = null;
                    _summary!.text = "";
                    _list!.Clear();
                    _controls!.SetEnabled(false);
                    _status!.text = reply.Message;
                }
            }
        }

        if (_window is null || _pending is not null || _token.Length == 0) return;
        if (_queued is { } command)
        {
            _queued = null;
            _pending = RequestAsync(command.Action, command.Value);
            _nextPoll = Time.unscaledTime + 2;
        }
        else if (Time.unscaledTime >= _nextPoll)
        {
            _pending = RequestAsync("status", null);
            _nextPoll = Time.unscaledTime + 2;
        }
    }

    private async Task<Reply> RequestAsync(string action, int? value)
    {
        try
        {
            using var response = await Http.PostAsJsonAsync("http://127.0.0.1:8888/api/bot-manager/population",
                new { token = _token, action, value }).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return new(action, await response.Content.ReadFromJsonAsync<BotPopulationSnapshot>().ConfigureAwait(false), "Réponse serveur vide.");
            return new(action, null, (int)response.StatusCode switch
            {
                401 => "Connexion expirée. Relancez le client depuis Jondo.",
                403 => "Accès administrateur refusé.",
                404 => "BotManager est indisponible sur ce serveur.",
                503 => "BotManager est temporairement indisponible.",
                _ => $"Commande refusée par le serveur (HTTP {(int)response.StatusCode})."
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new(action, null, "Connexion interrompue. Vérifiez l’état affiché avant de réessayer.");
        }
    }

    private void Open()
    {
        var documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
        VisualElement? layer = null;
        for (int i = 0; i < documents.Length; i++)
        {
            var root = documents[i]?.TryCast<UIDocument>()?.rootVisualElement;
            if (root is null || root.panel is null) continue;
            var high = UQueryExtensions.Q(root, "RootHigh", (string?)null);
            if (high?.panel is not null) { layer = high; break; }
            if (root.resolvedStyle.width > 0) layer = root;
        }
        if (layer is null) return;

        var window = new WindowFigma(true, "BotManager", "", true);
        window.name = "JondoBotManager";
        window.showCloseButton = true;
        window.header?.rightButton?.add_Clicked(Click(Close));
        window.style.position = Position.Absolute;
        window.style.left = 90;
        window.style.top = 85;
        window.style.width = 625;
        window.style.height = 425;
        var body = new VisualElement();
        body.style.flexGrow = 1;
        body.style.minHeight = 0;
        body.style.paddingLeft = body.style.paddingRight = 12;
        _summary = new Label();
        _summary.style.color = Accent;
        body.Add(_summary);

        _controls = Row();
        _target = new DofusTextField();
        _target.maxLength = 3;
        _target.placeholder = "Cible";
        _target.style.width = 90;
        _controls.Add(_target);
        _controls.Add(Button("Appliquer la cible", () =>
        {
            if (int.TryParse(_target.text, out int target) && target >= 0 && target <= _snapshot?.Limit)
                Queue("target", target);
            else _status!.text = $"Saisissez un nombre entre 0 et {_snapshot?.Limit}.";
        }));
        _controls.Add(Button("Arrêt global", ConfirmStop));
        _controls.Add(Button("Relancer", () => Queue("start")));
        _controls.SetEnabled(false);
        body.Add(_controls);

        _list = new ScrollView(ScrollViewMode.Vertical);
        _list.style.flexGrow = 1;
        _list.style.minHeight = 0;
        body.Add(_list);
        _status = new Label(_token.Length == 0 ? "Jeton indisponible. Lancez le jeu depuis le lanceur Jondo." : "Connexion au serveur…");
        _status.style.color = Accent;
        _status.style.whiteSpace = WhiteSpace.Normal;
        body.Add(_status);
        window.Add(body);
        layer.Add(window);
        _window = window;
        _nextPoll = 0;
    }

    private void Render(BotPopulationSnapshot snapshot)
    {
        _controls!.SetEnabled(true);
        _list!.Clear();
        if (snapshot.Stopped) _list.Add(new Label("Population arrêtée. Les combats engagés se terminent normalement."));
        if (snapshot.Bots.Length == 0) _list.Add(new Label("Aucun bot en jeu ou suspendu."));
        foreach (var bot in snapshot.Bots)
        {
            var row = Row();
            string state = bot.State switch
            {
                "fighting" => "En combat",
                "paused" => "Suspendu",
                "offline" => "Hors ligne",
                "connecting" => "Connexion",
                "leaving" => "Déconnexion",
                _ => "En jeu"
            };
            var label = new Label($"{bot.Name} · {state}" + (bot.Map.HasValue ? $" · Carte {bot.Map} / cellule {bot.Cell}" : ""));
            label.style.flexGrow = 1;
            row.Add(label);
            if (!snapshot.Stopped && bot.State != "leaving")
                row.Add(bot.PauseRequested
                    ? Button("Reprendre", () => Queue("resume", bot.Slot))
                    : Button("Suspendre", () => Queue("pause", bot.Slot)));
            _list.Add(row);
        }
    }

    private void ConfirmStop()
    {
        if (Time.unscaledTime <= _confirmStopUntil)
        {
            Queue("stop");
            _confirmStopUntil = -1;
        }
        else
        {
            _status!.text = "Cliquez une seconde fois sur Arrêt global pour confirmer.";
            _confirmStopUntil = Time.unscaledTime + 5;
        }
    }

    private void Queue(string action, int? value = null)
    {
        if (_snapshot is null || _queued is not null) return;
        _queued = (action, value);
        _status!.text = "Commande en cours…";
    }

    private void Close()
    {
        _window?.RemoveFromHierarchy();
        _window = null;
        _queued = null;
        _snapshot = null;
        _confirmStopUntil = -1;
    }

    private static VisualElement Row()
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        row.style.flexShrink = 0;
        return row;
    }

    private static VisualElement Button(string text, Action action)
    {
        var button = new VisualElement();
        button.style.backgroundColor = new Color(0.36f, 0.36f, 0.48f);
        button.style.borderTopLeftRadius = button.style.borderTopRightRadius = 4;
        button.style.borderBottomLeftRadius = button.style.borderBottomRightRadius = 4;
        button.style.paddingLeft = button.style.paddingRight = 10;
        button.style.paddingTop = button.style.paddingBottom = 4;
        button.style.marginRight = button.style.marginBottom = 4;
        var label = new Label(text);
        label.style.color = Color.white;
        label.pickingMode = PickingMode.Ignore;
        button.Add(label);
        button.AddManipulator(new Clickable(Click(action)).Cast<IManipulator>());
        return button;
    }

    private static Il2CppSystem.Action Click(Action action)
        => DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(action)
            ?? throw new InvalidOperationException("Impossible de créer le rappel Unity.");

    private sealed record Reply(string Action, BotPopulationSnapshot? Snapshot, string Message);
}
