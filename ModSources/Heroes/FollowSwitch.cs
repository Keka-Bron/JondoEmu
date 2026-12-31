using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Il2CppInterop.Runtime;
using UnityEngine.UIElements;

namespace Heroes
{
    /// <summary>
    /// The «heroes follow me» box at the left of the window's footer, in both clients. The choice is the server's
    /// (<c>heroes/follow</c>), the account's and kept there; a server that says nothing of it shows no box.
    /// </summary>
    public partial class HeroesMod
    {
        private static VisualElement _followBox, _followMark;
        private static bool _followChanging;
        /// <summary>What the server answered, until the list asked for after it comes.</summary>
        private static bool? _followSaid;

        private static readonly Dictionary<string, string[]> FollowTexts = new Dictionary<string, string[]>
        {
            ["label"] = new[] { "Los héroes me siguen", "Heroes follow me", "Les héros me suivent", "Os heróis me seguem", "Герои следуют за мной" },
            ["hint"] = new[]
            {
                "Desmarcado, tus héroes se quedan donde están cuando andas y cambias de mapa.\nAl combate y a la mazmorra solo entran los que estén en tu mapa.\nAl marcarlo vuelven contigo.",
                "Unticked, your heroes stay where they are when you walk and change map.\nOnly those on your map join a fight or go into a dungeon.\nTicked again, they come back to you.",
                "Décoché, vos héros restent où ils sont quand vous marchez et changez de carte.\nSeuls ceux qui sont sur votre carte entrent en combat ou en donjon.\nCoché à nouveau, ils reviennent vers vous.",
                "Desmarcado, seus heróis ficam onde estão quando você anda e muda de mapa.\nSó os que estiverem no seu mapa entram em combate ou na masmorra.\nAo marcar de novo, eles voltam até você.",
                "Если снять отметку, герои остаются на месте, когда вы идете и меняете карту.\nВ бой и в подземелье попадают только те, кто на вашей карте.\nЕсли отметить снова, они вернутся к вам.",
            },
            ["on"] = new[] { "Tus héroes te siguen.", "Your heroes follow you.", "Vos héros vous suivent.", "Seus heróis seguem você.", "Герои следуют за вами." },
            ["off"] = new[] { "Tus héroes se quedan donde están.", "Your heroes stay where they are.", "Vos héros restent où ils sont.", "Seus heróis ficam onde estão.", "Герои остаются на месте." },
            ["storage"] = new[]
            {
                "No se pudo guardar el ajuste. Inténtalo de nuevo.", "The setting could not be saved. Try again.",
                "Le réglage n'a pas pu être enregistré. Réessayez.", "Não foi possível salvar a configuração. Tente novamente.",
                "Не удалось сохранить настройку. Попробуйте еще раз.",
            },
        };

        private static string FollowText(string key)
            => FollowTexts[key][Language == "es" ? 0 : Language == "fr" ? 2 : Language == "pt" ? 3 : Language == "ru" ? 4 : 1];

        private static void BuildFollowSwitch(VisualElement footer)
        {
            _followBox = new VisualElement();
            _followBox.name = Pressable;
            _followBox.style.position = new StyleEnum<Position>(Position.Absolute);
            _followBox.style.left = new StyleLength(12f);
            _followBox.style.top = _followBox.style.bottom = new StyleLength(4f);
            _followBox.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _followBox.style.alignItems = new StyleEnum<Align>(Align.Center);

            var check = new VisualElement();
            check.pickingMode = PickingMode.Ignore;
            check.style.width = check.style.height = new StyleLength(14f);
            check.style.borderTopWidth = check.style.borderBottomWidth = check.style.borderLeftWidth = check.style.borderRightWidth = new StyleFloat(1f);
            check.style.borderTopColor = check.style.borderBottomColor = check.style.borderLeftColor = check.style.borderRightColor = new StyleColor(Gold);
            Round(check, 2f);
            _followMark = new VisualElement();
            _followMark.pickingMode = PickingMode.Ignore;
            _followMark.style.flexGrow = new StyleFloat(1f);
            _followMark.style.marginTop = _followMark.style.marginBottom = _followMark.style.marginLeft = _followMark.style.marginRight = new StyleLength(2f);
            _followMark.style.backgroundColor = new StyleColor(Gold);
            check.Add(_followMark);
            _followBox.Add(check);

            var label = Label(FollowText("label"), 13f, true);
            label.pickingMode = PickingMode.Ignore;
            label.style.marginLeft = new StyleLength(7f);
            label.style.marginBottom = new StyleLength(0f);
            label.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            _followBox.Add(label);

            _followBox.AddManipulator(new Clickable(Do(ChangeFollow)).Cast<IManipulator>());
            _followBox.RegisterCallback<PointerEnterEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                new Action<PointerEnterEvent>(_ => ShowFollowHint())), TrickleDown.NoTrickleDown);
            _followBox.RegisterCallback<PointerLeaveEvent>(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                new Action<PointerLeaveEvent>(_ => HideHint())), TrickleDown.NoTrickleDown);
            footer.Add(_followBox);
            RefreshFollowSwitch();
        }

        /// <summary>The hint over the box and from its left: beside it, as the others', it would leave the screen.</summary>
        private static void ShowFollowHint()
        {
            ShowHint(_followBox, FollowText("hint"));
            var layer = _hint?.parent;
            if (layer == null || _followBox == null) return;
            _hint.style.right = _hint.style.top = new StyleLength(StyleKeyword.Auto);
            _hint.style.left = new StyleLength(_followBox.worldBound.xMin - layer.worldBound.xMin);
            _hint.style.bottom = new StyleLength(layer.worldBound.yMax - _followBox.worldBound.yMin + 6f);
        }

        private static void ForgetFollowSwitch()
        {
            // The window may close with the pointer still on the box.
            if (_followBox != null) HideHint();
            _followBox = _followMark = null;
        }

        private static bool FollowOffered(out bool on)
        {
            on = true;
            if (_listCode != 200 || !(_list is JsonElement list) || list.ValueKind != JsonValueKind.Object
                || !list.TryGetProperty("followsMaster", out var value)) return false;
            if (!_polling) _followSaid = null;
            on = _followSaid ?? value.ValueKind == JsonValueKind.True;
            return true;
        }

        private static void RefreshFollowSwitch()
        {
            if (_followBox == null || _followMark == null) return;
            bool offered = FollowOffered(out bool on);
            _followBox.style.display = new StyleEnum<DisplayStyle>(offered ? DisplayStyle.Flex : DisplayStyle.None);
            _followBox.style.opacity = new StyleFloat(_followChanging ? 0.45f : 1f);
            _followMark.style.visibility = new StyleEnum<Visibility>(on ? Visibility.Visible : Visibility.Hidden);
        }

        private static void ChangeFollow()
        {
            if (_followChanging || !FollowOffered(out bool on)) return;
            _followChanging = true;
            Say("");
            RefreshFollowSwitch();
            Task.Run(async () =>
            {
                var (code, body) = await AskAsync("heroes/follow", new Dictionary<string, object> { ["on"] = on ? 0 : 1 });
                _toUnity.Enqueue(() =>
                {
                    _followChanging = false;
                    string why = body is JsonElement answer && answer.ValueKind == JsonValueKind.Object ? Str(answer, "error") : "";
                    if (code == 200)
                    {
                        _followSaid = !on;
                        Say(FollowText(on ? "off" : "on"), good: true);
                    }
                    else Say(code == 0 ? T("unreachable") : why == "storage" ? FollowText("storage") : why == "world" ? T("world") : T("error"));
                    Poll();
                    RefreshFollowSwitch();
                });
            });
        }
    }
}
