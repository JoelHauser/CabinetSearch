using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CabinetLooter
{
    /// <summary>
    /// Click handling for a heading, deliberately not a <see cref="Button"/>.
    ///
    /// A Button is a Selectable: clicking it makes it the EventSystem's selected object, and the
    /// input module then sends it navigation (Move) events from the Horizontal/Vertical axes, which
    /// are WASD. With Inventory Walker the player walks with WASD while the panel is open, so
    /// every step navigated the selection on to the panel's scrollbar and moved it, fighting the
    /// mouse wheel. A plain pointer-click handler is never selected and never navigated, and it
    /// does not handle scroll, so the wheel still bubbles up to the scroll area.
    /// </summary>
    internal sealed class HeadingClick : MonoBehaviour, IPointerClickHandler
    {
        public HeadingClick(System.IntPtr pointer) : base(pointer) { }

        public Action Clicked;

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
            {
                Clicked?.Invoke();
            }
        }
    }

    /// <summary>
    /// A drawer's heading: a small two-line bar above the drawer's grid, its name on top and its
    /// search state underneath. Two lines because drawers stand side by side, a cabinet to a row,
    /// so each heading is only a column wide.
    /// </summary>
    internal sealed class DrawerHeading
    {
        public static readonly Color LabelColor = new Color { r = 0.77f, g = 0.76f, b = 0.70f, a = 1f };
        public static readonly Color SearchingColor = new Color { r = 0.90f, g = 0.78f, b = 0.35f, a = 1f };
        public static readonly Color QueuedColor = new Color { r = 0.75f, g = 0.70f, b = 0.50f, a = 1f };
        public static readonly Color NotSearchedColor = new Color { r = 0.60f, g = 0.60f, b = 0.58f, a = 1f };
        public static readonly Color PartlyColor = new Color { r = 0.90f, g = 0.55f, b = 0.25f, a = 1f };
        public static readonly Color EmptyColor = new Color { r = 0.45f, g = 0.45f, b = 0.44f, a = 1f };
        public static readonly Color FoundColor = new Color { r = 0.62f, g = 0.62f, b = 0.58f, a = 1f };

        public const float Height = 32f;

        public GameObject Root;
        private RectTransform _bar;
        private TextMeshProUGUI _label;
        private TextMeshProUGUI _state;
        private string _labelText;
        private string _stateText;

        /// <param name="highlighted">The drawer the player opened: a brighter bar.</param>
        public static DrawerHeading Create(Transform parent, TextMeshProUGUI fontSource, float width, bool highlighted, Action clicked)
        {
            GameObject root = NewRect("CabinetLooter Heading", parent, width, Height);
            root.AddComponent<HeadingClick>().Clicked = clicked;

            // What is drawn sits on a child filling the root, so it can be nudged sideways to line
            // up with the grid below (see AlignTo) while the layout group keeps placing the root.
            var bar = UiObjects.NewRect("Bar");
            bar.transform.SetParent(root.transform, false);
            var barRect = bar.transform.Cast<RectTransform>();
            barRect.anchorMin = UMath.Vector2Zero;
            barRect.anchorMax = UMath.Vector2One;
            barRect.offsetMin = UMath.Vector2Zero;
            barRect.offsetMax = UMath.Vector2Zero;

            Image background = bar.AddComponent<Image>();
            background.color = new Color { r = 1f, g = 1f, b = 1f, a = highlighted ? 0.13f : 0.06f };
            background.raycastTarget = true;

            var heading = new DrawerHeading
            {
                Root = root,
                _bar = barRect,
                _label = NewText("Label", bar.transform, fontSource, 12f, TextAlignmentOptions.BottomLeft, 0.5f, 1f),
                _state = NewText("State", bar.transform, fontSource, 10f, TextAlignmentOptions.TopLeft, 0f, 0.5f)
            };
            heading._label.color = LabelColor;
            return heading;
        }

        /// <summary>One cabinet's drawers, side by side, top-left aligned.</summary>
        public static GameObject CreateRow(Transform parent, float spacing)
        {
            var go = UiObjects.NewRect("CabinetLooter Row");
            go.transform.SetParent(parent, false);
            HorizontalLayoutGroup row = go.AddComponent<HorizontalLayoutGroup>();
            row.spacing = spacing;
            row.childAlignment = TextAnchor.UpperLeft;
            row.childControlWidth = true;
            row.childControlHeight = true;
            row.childForceExpandWidth = false;
            row.childForceExpandHeight = false;
            return go;
        }

        /// <summary>One drawer: its heading above its grid, a fixed column wide, with room for the grid while it is hidden.</summary>
        public static GameObject CreateColumn(Transform parent, float width, float gridHeight)
        {
            var go = UiObjects.NewRect("CabinetLooter Drawer");
            go.transform.SetParent(parent, false);
            VerticalLayoutGroup column = go.AddComponent<VerticalLayoutGroup>();
            column.spacing = 2f;
            column.childAlignment = TextAnchor.UpperLeft;
            column.childControlWidth = true;
            column.childControlHeight = true;
            column.childForceExpandWidth = false;
            column.childForceExpandHeight = false;

            LayoutElement layout = go.AddComponent<LayoutElement>();
            layout.minWidth = width;
            layout.preferredWidth = width;
            layout.minHeight = Height + column.spacing + gridHeight;
            return go;
        }

        // IL2CPP array: GetWorldCorners fills it in place; a C# array would be copied and stay zero.
        private static readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> Corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);

        /// <summary>
        /// How far, in the heading's own units, the world-space x <paramref name="worldLeft"/> sits
        /// to the right of the heading's (unshifted) left edge.
        /// </summary>
        public float LeftEdgeGap(float worldLeft)
        {
            var root = Root.transform.Cast<RectTransform>();
            float scale = root.lossyScale.x;
            if (scale <= 0f)
            {
                return 0f;
            }
            root.GetWorldCorners(Corners);
            return (worldLeft - Corners[0].x) / scale;
        }

        /// <summary>Slides the bar sideways by <paramref name="shift"/>, keeping its width.</summary>
        public void Shift(float shift)
        {
            if (UMath.Abs(_bar.offsetMin.x - shift) < 0.01f)
            {
                return;
            }
            _bar.offsetMin = new Vector2 { x = shift, y = 0f };
            _bar.offsetMax = new Vector2 { x = shift, y = 0f };
        }

        public void Set(string label, string state, Color stateColor)
        {
            if (label != _labelText)
            {
                _labelText = label;
                _label.text = label;
            }
            if (state != _stateText)
            {
                _stateText = state;
                _state.text = state ?? string.Empty;
            }
            _state.color = stateColor;
        }

        /// <summary>A cabinet's title in cluster mode: text only, no bar, a little larger.</summary>
        public static GameObject CreateTitle(Transform parent, TextMeshProUGUI fontSource, float width, string text)
        {
            GameObject root = NewRect("CabinetLooter Title", parent, width, 22f);
            TextMeshProUGUI title = NewText("Text", root.transform, fontSource, 13f, TextAlignmentOptions.BottomLeft);
            title.color = LabelColor;
            title.fontStyle = FontStyles.Bold;
            title.text = text;
            return root;
        }

        /// <summary>
        /// An invisible raycast target filling its parent and ignored by layout, for the scroll
        /// wheel to land on over empty space.
        /// </summary>
        public static GameObject CreateScrollCatcher(Transform parent)
        {
            var go = UiObjects.NewRect("CabinetLooter ScrollCatcher");
            go.transform.SetParent(parent, false);
            var rect = go.transform.Cast<RectTransform>();
            rect.anchorMin = UMath.Vector2Zero;
            rect.anchorMax = UMath.Vector2One;
            rect.offsetMin = UMath.Vector2Zero;
            rect.offsetMax = UMath.Vector2Zero;

            go.AddComponent<LayoutElement>().ignoreLayout = true;

            Image image = go.AddComponent<Image>();
            image.color = new Color { r = 0f, g = 0f, b = 0f, a = 0f };
            image.raycastTarget = true;
            return go;
        }

        public static GameObject CreateSpacer(Transform parent, float height)
        {
            return NewRect("CabinetLooter Spacer", parent, 1f, height);
        }

        private static GameObject NewRect(string name, Transform parent, float width, float height)
        {
            var go = UiObjects.NewRect(name);
            go.transform.SetParent(parent, false);
            var rect = go.transform.Cast<RectTransform>();
            rect.sizeDelta = new Vector2 { x = width, y = height };

            LayoutElement layout = go.AddComponent<LayoutElement>();
            layout.minHeight = height;
            layout.preferredHeight = height;
            layout.preferredWidth = width;
            return go;
        }

        /// <param name="bandBottom">Bottom of the text's band, as a fraction of the parent's height.</param>
        /// <param name="bandTop">Top of the text's band, as a fraction of the parent's height.</param>
        private static TextMeshProUGUI NewText(string name, Transform parent, TextMeshProUGUI fontSource, float size, TextAlignmentOptions alignment,
            float bandBottom = 0f, float bandTop = 1f)
        {
            var go = UiObjects.NewRect(name);
            go.transform.SetParent(parent, false);
            var rect = go.transform.Cast<RectTransform>();
            rect.anchorMin = new Vector2 { x = 0f, y = bandBottom };
            rect.anchorMax = new Vector2 { x = 1f, y = bandTop };
            rect.offsetMin = new Vector2 { x = 6f, y = 0f };
            rect.offsetMax = new Vector2 { x = -6f, y = 0f };

            TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
            if (fontSource != null)
            {
                text.font = fontSource.font;
                text.fontSharedMaterial = fontSource.fontSharedMaterial;
            }
            text.fontSize = size;
            text.alignment = alignment;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;
            return text;
        }
    }

    /// <summary>IL2CPP stand-ins for managed-only Unity conveniences.</summary>
    internal static class UiObjects
    {
        /// <summary>
        /// new GameObject(name, typeof(RectTransform)): on IL2CPP the component list is an array of
        /// Il2CppSystem.Type, so the RectTransform is added after creation instead.
        /// </summary>
        public static GameObject NewRect(string name)
        {
            var go = new GameObject(name);
            go.AddComponent<RectTransform>();
            return go;
        }
    }
}
