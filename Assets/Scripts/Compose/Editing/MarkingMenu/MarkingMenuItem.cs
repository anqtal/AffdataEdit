using UnityEngine;
using UnityEngine.UI;
using Text = TMPro.TMP_Text;
using UnityEngine.EventSystems;
using LitMotion;
using LitMotion.Extensions;
using UnityEngine.Events;
using UnityEngine.InputSystem;

namespace Arcade.Compose.MarkingMenu
{
	public class MarkingMenuItem : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
	{
		public CanvasGroup ItemCanvasGroup;
		public RectTransform ItemRectTransform;
		public Text ItemText;
		public Image Background;
		public Color InColor, OutColor;

		[Header("Settings")]
		public string StartupText;
		public UnityEvent OnConfirmed = new UnityEvent();

		[Header("Sub Menu")]
		public bool HasSubMenu;
		public float EnterTimeThreshold = 0.4f;
		// Vertical menus cascade on hover, so the delay only absorbs rows crossed in passing.
		private const float VerticalHoverDelay = 0.2f;
		public MarkingMenuItem[] SubItems;
		public UnityEvent OnHangOver = new UnityEvent();

		// Vertical-only runtime overrides; the ring menu keeps the serialized structure.
		internal MarkingMenuItem[] VerticalSubItems;
		internal bool VerticalLeaf;
		internal bool KeepsMenuOpen;
		internal bool ClickConfirms;
		internal int VerticalColumn;
		internal float VerticalWidth;
		internal string VerticalCaption;
		internal System.Func<string> IconKind;
		// This is per shown page. Preserve the raw children for rebuilding a
		// submenu after its configuration, or the active layout, changes.
		internal bool MenuSubmenuEmpty;
		internal bool HasRawVerticalSubMenu => !VerticalLeaf && (VerticalSubItems ?? (HasSubMenu ? SubItems : null))?.Length > 0;
		internal bool HasVerticalSubMenu => !MenuSubmenuEmpty && HasRawVerticalSubMenu;

		public float Degree { get; set; }
		public string Text
		{
			get
			{
				return ItemText.text;
			}
			set
			{
				caption = value;
				ItemText.text = value + (HasSubMenu && !MenuSubmenuEmpty && !verticalStyle ? " ·" : "");
			}
		}
		public Vector2 Position
		{
			get
			{
				return ItemRectTransform.anchoredPosition;
			}
			set
			{
				ItemRectTransform.anchoredPosition = value;
			}
		}

		public bool PointerInItem { get; private set; }
		internal bool PointerHighlighted => PointerInItem && (!gridStyle ||
			(AdeMarkingMenuManager.Instance && AdeMarkingMenuManager.Instance.CanGridPointerSelect(this)));
		// Keeps a vertical row highlighted while its cascaded submenu is open.
		internal bool Expanded
		{
			get => expanded;
			set { expanded = value; ApplyTheme(); }
		}
		public bool PointerHangOver
		{
			get
			{
				return PointerHighlighted && pointerInItemTiming > (verticalStyle ? VerticalHoverDelay : EnterTimeThreshold);
			}
		}
		private float pointerInItemTiming;
		private bool active = false;
		private bool initialized;
		private ContextMenuLayout menuLayout;
		private bool verticalStyle => menuLayout == ContextMenuLayout.Vertical;
		private bool gridStyle => menuLayout == ContextMenuLayout.Grid;
		private bool renderedGridHighlight;
		private bool expanded;
		private string caption;
		private Image separator;
		private ContextMenuIcon icon, gridIcon;
		private Text chevron;
		private MotionHandle fadeMotion;
		private int themeRevision = -1;
		private int panelCorners;
		private bool backdropApplied;

		private void Start()
		{
			InitializeText();
			ApplyTheme();
		}
		private void InitializeText()
		{
			if (initialized) return;
			Text = StartupText;
			initialized = true;
		}
		private void OnDestroy()
		{
			fadeMotion.TryCancel();
		}
		public void Show(ContextMenuLayout menuLayout = ContextMenuLayout.Circular, int depth = 0)
		{
			gameObject.SetActive(true);
			this.menuLayout = menuLayout;
			bool vertical = verticalStyle, grid = gridStyle;
			InitializeText();
			Text = caption;
			if (vertical && VerticalCaption != null) ItemText.text = VerticalCaption;
			if (vertical && IconKind != null) SetIcon(IconKind());
			var layout = GetComponent<VerticalLayoutGroup>();
			layout.enabled = !grid;
			layout.childAlignment = vertical ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
			layout.childForceExpandWidth = vertical;
			var padding = layout.padding;
			padding.top = padding.bottom = vertical ? 4 : 12;
			padding.left = vertical ? 48 : 12;
			padding.right = vertical ? 28 : 12;
			if (icon) icon.gameObject.SetActive(vertical);
            if (grid)
            {
                if (!gridIcon) gridIcon = CreateIcon();
                gridIcon.Kind = GetGridIconKind();
                gridIcon.SetVerticesDirty();
            }
            if (gridIcon) gridIcon.gameObject.SetActive(grid);
			bool showChevron = vertical && HasVerticalSubMenu;
			if (showChevron && !chevron)
			{
				var go = new GameObject("SubmenuArrow", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI), typeof(LayoutElement));
				go.layer = gameObject.layer;
				go.transform.SetParent(transform, false);
				go.GetComponent<LayoutElement>().ignoreLayout = true;
				chevron = go.GetComponent<Text>();
				AdeEditorText.Configure(chevron, AdeEditorText.CaptionSize);
				chevron.alignment = TMPro.TextAlignmentOptions.Center;
				chevron.raycastTarget = false;
				AdeUiIcons.SetText(chevron, AdeUiIcons.Expand);
				// 24px from the right edge, which also centres it in a 48px submenu button.
				var rect = chevron.rectTransform;
				rect.anchorMin = rect.anchorMax = new Vector2(1, .5f);
				rect.anchoredPosition = new Vector2(-24, 0);
				rect.sizeDelta = new Vector2(24, 24);
			}
			if (chevron) chevron.gameObject.SetActive(showChevron);
			if (separator) separator.gameObject.SetActive(false);
			var fitter = GetComponent<ContentSizeFitter>();
			fitter.horizontalFit = fitter.verticalFit = grid
                ? ContentSizeFitter.FitMode.Unconstrained : ContentSizeFitter.FitMode.PreferredSize;
			active = true;
			ItemCanvasGroup.blocksRaycasts = true;
			GetComponent<Canvas>().sortingOrder = AdeMarkingMenuManager.MenuSortingOrder + (vertical ? 1 + depth * 2 : 0);
			fadeMotion.TryComplete();
			ApplyTheme();
			LayoutRebuilder.ForceRebuildLayoutImmediate(ItemRectTransform);
            if (!vertical && !grid && (name == "S" || name == "SI" || name == "SO" || name == "B"
                || name == "SISI" || name == "SISO" || name == "SOSI" || name == "SOSO"))
            {
                fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                ItemRectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, ItemText.GetPreferredValues("SoSo").x + 24);
                LayoutRebuilder.ForceRebuildLayoutImmediate(ItemRectTransform);
            }
			fadeMotion = LMotion.Create(ItemCanvasGroup.alpha, 1f, 0.15f)
				.WithEase(Ease.OutQuad).WithScheduler(MotionScheduler.Update)
				.BindToAlpha(ItemCanvasGroup);
		}
		internal void SetIcon(string kind)
		{
			if (!icon)
			{
                icon = CreateIcon();
				var rect = icon.rectTransform;
				rect.anchorMin = rect.anchorMax = new Vector2(0, .5f);
				rect.anchoredPosition = new Vector2(24, 0);
				rect.sizeDelta = new Vector2(24, 24);
			}
			icon.Kind = kind;
			icon.SetVerticesDirty();
			icon.gameObject.SetActive(verticalStyle);
		}
        private ContextMenuIcon CreateIcon()
        {
            // The shared name lets the existing clone cleanup discard both styles' runtime icons.
            var go = new GameObject("ContextMenuIcon", typeof(RectTransform), typeof(ContextMenuIcon), typeof(LayoutElement));
            go.layer = gameObject.layer;
            go.transform.SetParent(transform, false);
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            var result = go.GetComponent<ContextMenuIcon>();
            result.raycastTarget = false;
            return result;
        }

        private string GetGridIconKind()
        {
            // Vertical submenu icons can be mutable checkmarks. The grid instead depicts
            // the original radial action without changing its caption or semantics.
            switch (caption)
            {
                case "切换虚实": return "switch-void";
                case "切换颜色": return "switch-color";
                case "更多类型": return "more";
                case "加在 Arc 上": return "create-arctap";
                case "单独创建": return "create-single-arctap";
                case "取消": return "cancel";
                case "返回": return "back";
                case "S": return "curve-s";
                case "Si": return "curve-si";
                case "So": return "curve-so";
                case "B": return "curve-b";
                case "SiSi": return "curve-sisi";
                case "SiSo": return "curve-siso";
                case "SoSi": return "curve-sosi";
                case "SoSo": return "curve-soso";
            }
            if (icon && !string.IsNullOrEmpty(icon.Kind)) return icon.Kind;
            // Ongoing-operation providers bypass the configurable catalogue.
            switch (caption)
            {
                case "网格线": return "grid";
                case "删除": return "delete";
                case "退出": return "create-exit";
                case "不创建": return "create-none";
                default: return "action";
            }
        }

        internal float GridPreferredSize => Mathf.Max(96, Mathf.Ceil(ItemText.GetPreferredValues(ItemText.text).x + 16));

        internal void SetGridSize(float size)
        {
            ItemRectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, size);
            ItemRectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, size);
            var textRect = ItemText.rectTransform;
            textRect.anchorMin = new Vector2(0, 0);
            textRect.anchorMax = new Vector2(1, 0);
            textRect.pivot = new Vector2(.5f, .5f);
            textRect.anchoredPosition = new Vector2(0, size * .25f);
            textRect.sizeDelta = new Vector2(-size * .14f, size * .28f);
            var iconRect = gridIcon.rectTransform;
            iconRect.anchorMin = iconRect.anchorMax = new Vector2(.5f, .64f);
            iconRect.pivot = new Vector2(.5f, .5f);
            iconRect.anchoredPosition = Vector2.zero;
            iconRect.sizeDelta = Vector2.one * Mathf.Min(36, size * .35f);
            LayoutRebuilder.ForceRebuildLayoutImmediate(ItemRectTransform);
        }

		internal void RefreshTheme() => ApplyTheme();
		internal void RefreshVerticalState()
		{
			if (IconKind != null) SetIcon(IconKind());
			ApplyTheme();
		}
		internal void SetRowSize(float width, float height, bool dividerAfter = true, int corners = 0)
		{
			panelCorners = corners;
			ApplyTheme();
			var fitter = GetComponent<ContentSizeFitter>();
			fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.Unconstrained;
			ItemRectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
			ItemRectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
			if (!separator)
			{
				var go = new GameObject("ContextMenuRowDivider", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
				go.layer = gameObject.layer;
				go.transform.SetParent(transform, false);
				go.GetComponent<LayoutElement>().ignoreLayout = true;
				separator = go.GetComponent<Image>();
				separator.raycastTarget = false;
				var rect = separator.rectTransform;
				rect.anchorMin = Vector2.zero;
				rect.anchorMax = new Vector2(1, 0);
				rect.offsetMin = new Vector2(12, 0);
				rect.offsetMax = new Vector2(-12, 1);
			}
			separator.color = AdeUiTheme.Current.Border;
			separator.gameObject.SetActive(dividerAfter);
			LayoutRebuilder.ForceRebuildLayoutImmediate(ItemRectTransform);
		}
		public void Hide()
		{
			active = false;
			expanded = false;
			ItemCanvasGroup.blocksRaycasts = false;
			PointerInItem = false;
			pointerInItemTiming = 0;
			fadeMotion.TryComplete();
			if (verticalStyle)
			{
				ItemCanvasGroup.alpha = 0;
				gameObject.SetActive(false);
				return;
			}
			fadeMotion = LMotion.Create(ItemCanvasGroup.alpha, 0f, 0.15f)
				.WithEase(Ease.OutQuad).WithScheduler(MotionScheduler.Update)
				.WithOnComplete(() =>
				{
					ApplyTheme();
					if (!active)
					{
						gameObject.SetActive(false);
					}
				})
				.BindToAlpha(ItemCanvasGroup);
		}

		public void OnPointerEnter(PointerEventData data)
		{
			if (active)
			{
				PointerInItem = true;
				ApplyTheme();
				pointerInItemTiming = 0;
			}
		}
		public void OnPointerExit(PointerEventData data)
		{
			if (active)
			{
				PointerInItem = false;
				ApplyTheme();
				pointerInItemTiming = 0;
			}
		}
		public void OnPointerClick(PointerEventData data)
		{
			if (active && data.button == PointerEventData.InputButton.Left)
				AdeMarkingMenuManager.Instance.ClickItem(this);
		}
		private void ApplyTheme()
		{
			bool highlighted = PointerHighlighted;
			renderedGridHighlight = highlighted;
			if (!AdeUiTheme.Instance)
			{
				Background.color = highlighted ? InColor : OutColor;
				return;
			}
			themeRevision = AdeUiTheme.Revision;
			Background.sprite = verticalStyle
				? (panelCorners == 0 ? null : AdeUiTheme.VerticalContextMenuHighlight(panelCorners))
				: AdeUiTheme.ContextMenuSurface(highlighted);
			Background.type = Background.sprite ? Image.Type.Sliced : Image.Type.Simple;
			// Grid tiles are translucent so the chart stays visible; dark theme also dims
			// the panel fill so light labels keep their contrast over bright notes.
			// Once the frozen blur is ready its material blends the fill itself, so the tile is opaque.
			var backdrop = gridStyle && AdeMarkingMenuManager.Instance ? AdeMarkingMenuManager.Instance.GridBackdropMaterial(highlighted) : null;
			float gridTint = AdeUiTheme.Dark && !highlighted ? backdrop ? .7f : .6f : 1;
			if (backdrop || backdropApplied)
			{
				Background.material = backdrop;
				backdropApplied = backdrop;
			}
			Background.color = verticalStyle ? (highlighted || expanded ? AdeUiTheme.ContextMenuSelection : Color.clear)
				: gridStyle ? new Color(gridTint, gridTint, gridTint, backdrop ? 1 : highlighted ? .85f : .75f) : Color.white;
			Background.rectTransform.sizeDelta = Vector2.zero;
			AdeEditorText.Configure(ItemText, gridStyle ? AdeEditorText.CaptionSize : verticalStyle ? 26 : AdeEditorText.BodySize);
            if (gridStyle)
            {
                // Keep the exact single-line wording visible even if the grid must shrink.
                ItemText.enableAutoSizing = true;
                ItemText.fontSizeMin = 8;
                ItemText.fontSizeMax = AdeEditorText.CaptionSize;
            }
			ItemText.alignment = verticalStyle ? TMPro.TextAlignmentOptions.Left : TMPro.TextAlignmentOptions.Center;
			ItemText.color = AdeUiTheme.Current.Text;
			if (icon) icon.color = AdeUiTheme.Current.Muted;
            if (gridIcon) gridIcon.color = highlighted ? AdeUiTheme.Current.Text : AdeUiTheme.Current.Muted;
			if (chevron) chevron.color = AdeUiTheme.Current.Muted;
			var shadow = Background.GetComponent<Shadow>();
			if (shadow)
			{
				// A drop shadow would show through a translucent grid tile as a dark offset copy.
				shadow.enabled = !verticalStyle && !gridStyle;
				shadow.effectColor = new Color(0, 0, 0, AdeUiTheme.Dark || highlighted ? .24f : .12f);
			}
		}

		private void Update()
		{
			if (themeRevision != AdeUiTheme.Revision) ApplyTheme();
			if ((verticalStyle || Mouse.current != null && Mouse.current.rightButton.isPressed) && PointerHighlighted)
			{
				pointerInItemTiming += Time.deltaTime;
			}
			else if (gridStyle) pointerInItemTiming = 0;
		}

		private void LateUpdate()
		{
			// Returning exactly to the opening point can occur inside the same
			// tile without an exit event, so reconcile highlight and dwell here.
			if (!gridStyle || !active) return;
			bool highlighted = PointerHighlighted;
			if (renderedGridHighlight != highlighted) ApplyTheme();
			if (!highlighted) pointerInItemTiming = 0;
		}
	}
}
