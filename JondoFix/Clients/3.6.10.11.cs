// The names of the client 3.6.10.11 (and 3.6.10.10, which has the same ones).
//
// The client's own classes come with scrambled names that change with every version. This folder has one
// file per client with the same list of names, and it is the only place of the mod where the scrambled
// ones are written: JondoFix.csproj compiles the file of the client it is built for. See «The client mod» in docs/protocol-targets.md.
global using AddressableIcons = Il2Cpp.rd;
global using ChangeCharacterAction = Il2Cpp.cww;
global using MapComplementaryInfo = Il2Cpp.ccn;
global using MenuEntry = Il2CppCore.Services.UI.MainMenu.BannerMenu.fmp;
global using MessageBus = Il2Cpp.ezp;
global using MonsterGroup = Il2Cpp.ein;
global using MonsterOfGroup = Il2Cpp.fl;
global using NoticeAction = Il2Cpp.bfv;
global using NpcQuestion = Il2Cpp.cjk;
global using QuestMarkWait = Il2CppCore.Services.Entities.RoleplayEntitiesService.RoleplayEntitiesService.ehs;
global using ReconnectHandler = Il2Cpp.ecx;
global using ReconnectToken = Il2Cpp.kqr;
global using ReconnectTokenHandler = Il2Cpp.ecy;
global using RefreshOgrinesAction = Il2Cpp.djp;
global using ShopConfirmation = Il2Cpp.cqs;
global using ShopConfirmationReceiver = Il2Cpp.fxw;
global using ShopPurchase = Il2Cpp.djg;
global using TextRules = Il2Cpp.pu;
global using WebService = Il2Cpp.dwe;

using System.Reflection;
using Il2CppAnkama.SpinConnection;
using Il2CppCore.Services.UI.MainMenu;
using UnityEngine.UIElements;

namespace JondoFix
{
    internal static class ClientNames
    {
        internal const string Version = "3.6.10.11";

        /// <summary>The shop's place in the bar of buttons.</summary>
        internal const int ShopEntry = 10;

        /// <summary>How the scene names an actor: this, whatever it is, and its id after the last <see cref="BeforeActorId"/>.</summary>
        internal const string ActorPrefix = "entity_";
        internal const char BeforeActorId = '_';

        /// <summary>The map's manager, for the guards of CartographyManager; empty when this client does not need them.</summary>
        internal const string Cartography = "eud";

        // The wait for an NPC's figure before his quest's mark goes over him: what it asks -- the client has the
        // same question four times over -- and what puts the mark on.
        internal static readonly string[] QuestMarkAsks = { nameof(QuestMarkWait.xyh), nameof(QuestMarkWait.nmd), nameof(QuestMarkWait.kqb), nameof(QuestMarkWait.dqf) };
        internal static long ActorId(this QuestMarkWait wait) => wait.dngv.dgdl;
        internal static System.Reflection.MethodBase PutsMarkOn()
            => HarmonyLib.AccessTools.DeclaredMethod(typeof(Il2CppCore.Rendering.Entity.Display.EntityDisplay), "rjh",
                   new[] { typeof(Il2Cpp.dsa), typeof(UnityEngine.GameObject), typeof(Il2CppAnkama.Animations.Rendering.IApplyMaterialSortOrder), typeof(bool) })
               ?? throw new System.MissingMethodException("EntityDisplay.rjh");
        internal static UnityEngine.GameObject ObjectOfMark(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase mark)
            => mark.Cast<UnityEngine.GameObject>();

        // Methods the mod hooks.
        internal const string MenuBuilt = nameof(BannerMenu.bgrt);
        internal const string MenuShopPressed = nameof(BannerMenu.bgtp);
        internal const string Reconnect = nameof(ReconnectHandler.vtz);
        internal const string ReconnectTokenReceived = nameof(ReconnectTokenHandler.vub);

        /// <summary>What the client takes out of the names and the lines of chat that are written: [^\u0000-\u017F]+.</summary>
        internal static Il2CppSystem.Text.RegularExpressions.Regex Unwritten
        {
            get => TextRules.ddnv;
            set => TextRules.ddnv = value;
        }

        /// <summary>What every text field makes of what is written in it: letter by letter, those that the client has.</summary>
        internal const string FieldFilter = nameof(TextRules.pgh);

        /// <summary>Whether a line has letters that the client does not send to a channel.</summary>
        internal const string ChatRefuses = nameof(TextRules.pgi);

        // The windows' common base.
        internal static VisualElement Root<T>(this Il2Cpp.fzy<T> window) => window.fktr;
        internal static MessageBus Bus<T>(this Il2Cpp.fzy<T> window) => window.fktz;
        internal static void CloseWindow<T>(this Il2Cpp.fzy<T> window) => window.bjny();

        // Messages between the client's own parts.
        internal static void Send<T>(this MessageBus bus, T action) => bus.bdgr(action);
        internal static void Notify<T>(this MessageBus bus, T notice) => bus.bdgu(notice);

        // The bar of buttons.
        internal static Il2Cpp.lr Entry(this BannerMenu menu, MenuEntry which) => menu.bgvc(which);
        internal static Il2CppCore.UILogic.Components.Slots.Slot EntrySlot(this BannerMenu menu, MenuEntry which) => menu.bgvd(which);
        internal static void RefreshEntry(this BannerMenu menu, MenuEntry which) => menu.bgve(which);
        internal static void Enable(this Il2Cpp.lr entry, Il2CppSystem.Func<bool> available) { entry.dcqy = available; entry.fgun = true; }

        // What a message or a model holds.
        internal static long MapId(this MapComplementaryInfo info) => info.fizx;
        internal static short SubAreaId(this MapComplementaryInfo info) => info.fizy;
        internal static int MessageId(this NpcQuestion question) => question.fjju;
        internal static Il2CppSystem.Collections.Generic.List<string> Words(this NpcQuestion question) => question.fjjv;
        internal static MonsterOfGroup Leader(this MonsterGroup group) => group.dnmt;
        internal static Il2CppSystem.Collections.Generic.List<MonsterOfGroup> Underlings(this MonsterGroup group) => group.dnmu;
        internal static int MonsterId(this MonsterOfGroup monster) => monster.dbjj;
        internal static int Grade(this MonsterOfGroup monster) => monster.dbjk;

        // The shop.
        internal static Il2CppCore.UILogic.Web.Shop.Data.ShopArticleData Article(this ShopPurchase purchase) => purchase.dibw;
        internal static void SetBalance(this ShopConfirmation message, uint balance) => message.dxkx = balance;
        internal static bool InOgrines(this ShopConfirmation message) => message.dxkz;
        internal static void SetInOgrines(this ShopConfirmation message, bool value) => message.dxkz = value;

        // Going back to the choice of character.
        internal static bool Accepted(this ReconnectToken token) => token.fysf;
        internal static bool IsReconnecting(this ReconnectTokenHandler handler) => handler.dlqe == null || handler.dlqe.dlqq != null;
        internal static MessageBus Bus(this ReconnectTokenHandler handler) => handler.dlqe?.dlqf;
        internal static int ServerId(this ReconnectTokenHandler handler) => handler.dlqe?.dlqg?.fjwd?.id ?? 0;

        // ─── What only this client needs ───

        /// <summary>The library of the chat service checks the server's answer by itself: it is always taken as good.</summary>
        internal static int SkipConnectionCheck(HarmonyLib.Harmony harmony)
        {
            int patched = 0;
            var prefix = new HarmonyLib.HarmonyMethod(typeof(ClientNames).GetMethod(nameof(Accept), BindingFlags.NonPublic | BindingFlags.Static));
            foreach (var method in typeof(SpinProtocol).GetMethods())
            {
                if (method.Name != nameof(SpinProtocol.CheckAuthentication)) continue;
                harmony.Patch(method, prefix: prefix);
                patched++;
            }
            return patched;
        }

        private static bool Accept(out SpinProtocol.ConnectionErrors optConnError, ref bool __result)
        {
            optConnError = SpinProtocol.ConnectionErrors.NoneOrOtherOrUnknown;
            __result = true;
            return false;
        }
    }
}
