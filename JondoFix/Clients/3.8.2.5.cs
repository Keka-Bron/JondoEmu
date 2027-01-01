// The names of the client 3.8.2.5.
//
// The client's own classes come with scrambled names that change with every version. This folder has one
// file per client with the same list of names, and it is the only place of the mod where the scrambled
// ones are written: JondoFix.csproj compiles the file of the client it is built for. See «The client mod» in docs/protocol-targets.md.
global using AddressableIcons = Il2Cpp.sf;
global using ChangeCharacterAction = Il2Cpp.cye;
global using MapComplementaryInfo = Il2Cpp.cde;
global using MenuEntry = Il2CppCore.Services.UI.MainMenu.BannerMenu.gdz;
global using MessageBus = Il2Cpp.fpd;
global using MonsterGroup = Il2Cpp.eyc;
global using MonsterOfGroup = Il2Cpp.fh;
global using NoticeAction = Il2Cpp.bfx;
global using NpcQuestion = Il2Cpp.ckk;
global using QuestMarkWait = Il2Cpp.exg.exf;
global using ReconnectHandler = Il2Cpp.esk;
global using ReconnectToken = Il2Cpp.ksv;
global using ReconnectTokenHandler = Il2Cpp.esk;
global using RefreshOgrinesAction = Il2Cpp.dlh;
global using HaloRenderer = Il2Cpp.gas;
global using ShopConfirmation = Il2Cpp.cru;
global using ShopConfirmationReceiver = Il2Cpp.gpe;
global using ShopPurchase = Il2Cpp.dky;
global using TextRules = Il2Cpp.qv;
global using WebService = Il2Cpp.eno;

using Il2CppCore.Services.UI.MainMenu;
using Il2CppCore.Features.Fight.FightStates.State;
using UnityEngine.UIElements;

namespace JondoFix
{
    internal static class ClientNames
    {
        internal const string Version = "3.8.2.5";

        /// <summary>The shop's place in the bar of buttons.</summary>
        internal const int ShopEntry = 10;

        /// <summary>How the scene names an actor: this, whatever it is, and its id after the last <see cref="BeforeActorId"/>.</summary>
        internal const string ActorPrefix = "Entity ";
        internal const char BeforeActorId = ' ';

        /// <summary>The map's manager, for the guards of CartographyManager; empty when this client does not need them.</summary>
        internal const string Cartography = "";

        // Methods the mod hooks.
        internal const string MenuBuilt = nameof(BannerMenu.bjwr);
        internal const string MenuShopPressed = nameof(BannerMenu.bjyn);
        internal const string Reconnect = nameof(ReconnectHandler.yqk);
        internal const string ReconnectTokenReceived = nameof(ReconnectTokenHandler.yqn);

        // The wait for an NPC's figure before his quest's mark goes over him: what it asks, and what puts the mark on.
        internal static readonly string[] QuestMarkAsks = { nameof(QuestMarkWait.bavf) };
        internal static long ActorId(this QuestMarkWait wait) => wait.dsot.fkje;
        internal static System.Reflection.MethodBase PutsMarkOn()
            => HarmonyLib.AccessTools.DeclaredMethod(typeof(Il2CppCore.Rendering.Entity.CoreAnimatedEntity.AnimatedEntity), "rmm",
                   new[] { typeof(Il2CppCore.Rendering.Entity.CoreAnimatedEntity.AnimatedEntity.xk), typeof(Il2Cpp.heo), typeof(bool), typeof(bool) })
               ?? throw new System.MissingMethodException("AnimatedEntity.rmm");
        internal static UnityEngine.GameObject ObjectOfMark(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase mark)
            => mark.Cast<Il2CppAnkama.Animations.Animator2D>().gameObject;

        // Native halo mark updates (same signature in this client's four generated paths).
        internal static readonly string[] HaloRefreshMethods = { "bjaa", "kyg", "eqy", "caa" };

        // The authoritative current snapshot, not an EntityHaloInfo captured by a movement callback.
        internal static FightState CurrentFightState(this HaloRenderer renderer) => renderer.dyhi?.forc?.wcj();
        internal static bool TryCurrentHalo(this FightState state, long actor, int halo, long caster, out EntityHaloInfo info)
        {
            // Do not call win(..., out EntityHaloInfo): this client's generated wrapper
            // reserves an IntPtr for the 48-byte non-blittable native value-type output.
            // The native win itself selects the first entry of wip's list; read that
            // reference-returning list instead, without a native by-ref struct boundary.
            var matches = state.wip(actor, halo, caster);
            info = matches != null && matches.Count > 0 ? matches[0] : null;
            return info != null;
        }

        /// <summary>What the client takes out of the names and the lines of chat that are written: [^\u0000-\u017F]+.</summary>
        internal static Il2CppSystem.Text.RegularExpressions.Regex Unwritten
        {
            get => TextRules.dgfs;
            set => TextRules.dgfs = value;
        }

        /// <summary>What every text field makes of what is written in it: letter by letter, those that the client has.</summary>
        internal const string FieldFilter = nameof(TextRules.pwn);

        /// <summary>Whether a line has letters that the client does not send to a channel.</summary>
        internal const string ChatRefuses = nameof(TextRules.pwo);

        // The windows' common base.
        internal static VisualElement Root<T>(this Il2Cpp.gqx<T> window) => window.foyf;
        internal static MessageBus Bus<T>(this Il2Cpp.gqx<T> window) => window.foyo;
        internal static void CloseWindow<T>(this Il2Cpp.gqx<T> window) => window.bmnh();

        // Messages between the client's own parts.
        internal static void Send<T>(this MessageBus bus, T action) => bus.bgcf(action);
        internal static void Notify<T>(this MessageBus bus, T notice) => bus.bgci(notice);

        // The bar of buttons.
        internal static Il2Cpp.lr Entry(this BannerMenu menu, MenuEntry which) => menu.bkaa(which);
        internal static Il2CppCore.UILogic.Components.Slots.Slot EntrySlot(this BannerMenu menu, MenuEntry which) => menu.bkab(which);
        internal static void RefreshEntry(this BannerMenu menu, MenuEntry which) => menu.bkac(which);
        internal static void Enable(this Il2Cpp.lr entry, Il2CppSystem.Func<bool> available) { entry.dfdy = available; entry.fkuk = true; }

        // What a message or a model holds.
        internal static long MapId(this MapComplementaryInfo info) => info.fmzc;
        internal static short SubAreaId(this MapComplementaryInfo info) => info.fmzd;
        internal static int MessageId(this NpcQuestion question) => question.fnjt;
        internal static Il2CppSystem.Collections.Generic.List<string> Words(this NpcQuestion question) => question.fnju;
        internal static MonsterOfGroup Leader(this MonsterGroup group) => group.dsuq;
        internal static Il2CppSystem.Collections.Generic.List<MonsterOfGroup> Underlings(this MonsterGroup group) => group.dsur;
        internal static int MonsterId(this MonsterOfGroup monster) => monster.ddvr;
        internal static int Grade(this MonsterOfGroup monster) => monster.ddvs;

        // The shop.
        internal static Il2CppCore.UILogic.Web.Shop.Data.ShopArticleData Article(this ShopPurchase purchase) => purchase.dkjv;
        internal static void SetBalance(this ShopConfirmation message, uint balance) => message.ects = balance;
        internal static bool InOgrines(this ShopConfirmation message) => message.ectu;
        internal static void SetInOgrines(this ShopConfirmation message, bool value) => message.ectu = value;

        // Going back to the choice of character.
        internal static bool Accepted(this ReconnectToken token) => token.gczw;
        internal static bool IsReconnecting(this ReconnectTokenHandler handler) => handler.dqya != null;
        internal static MessageBus Bus(this ReconnectTokenHandler handler) => handler.dqxq;
        internal static int ServerId(this ReconnectTokenHandler handler) => handler.dqxr?.foat?.id ?? 0;

        // ─── What only this client needs ───

        /// <summary>This client's library takes the server's word for it: there is nothing to skip.</summary>
        internal static int SkipConnectionCheck(HarmonyLib.Harmony harmony) => 0;
    }
}
