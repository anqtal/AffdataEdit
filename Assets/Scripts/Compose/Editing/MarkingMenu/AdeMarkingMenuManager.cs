using System.Collections.Generic;
using UnityEngine;
using Arcade.Util.UnityExtension;
using Arcade.Compose.MarkingMenu;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Arcade.Compose
{
	public abstract class AdeMarkingMenuItemProvider : MonoBehaviour
	{
		public virtual bool IsOnlyMarkingMenu { get => false; }
		public virtual MarkingMenuItem[] MarkingMenuItems { get => null; }
	}
	public partial class AdeMarkingMenuManager : MonoBehaviour
	{
		public static AdeMarkingMenuManager Instance { get; private set; }

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void ResetStaticState() => Instance = null;
		public static bool BlocksEditorInput => Instance && (Instance.isOn || Instance.consumedFrame == Time.frameCount);
		public bool IsOpen => isOn;
		internal const int MenuSortingOrder = 30;

		public MarkingMenuLine Line;
		public List<AdeMarkingMenuItemProvider> Providers = new List<AdeMarkingMenuItemProvider>();

		private readonly Stack<MenuPage> shownItems = new Stack<MenuPage>();
		private readonly List<MarkingMenuItem> parentItems = new List<MarkingMenuItem>();
		private ContextMenuLayout menuLayout;
		private bool verticalStyle => menuLayout == ContextMenuLayout.Vertical;
		private bool gridStyle => menuLayout == ContextMenuLayout.Grid;
		private Vector2 gridPointerOrigin;
		internal bool GridPointerArmed
		{
			get
			{
				if (!gridStyle) return true;
				var mouse = Mouse.current;
				if (mouse == null) return false;
				// An unchanged opening pixel is a neutral gesture, even if edge
				// clamping places a tile there. Any actual movement can select it.
				// Read raw screen coordinates live: there is no UI-unit dead zone
				// and no cached flag delaying eligibility by another frame.
				Vector2 point = mouse.position.ReadValue();
				return point.x != gridPointerOrigin.x || point.y != gridPointerOrigin.y;
			}
		}
		internal bool CanGridPointerSelect(MarkingMenuItem item) => !gridStyle || item && GridPointerArmed;
		private struct Placement
		{
			public Vector2 Position;
			public float Degree;
			public float Size;
		}
		private sealed class MenuPage
		{
			public readonly MarkingMenuItem[] Items;
			public readonly Vector2 Origin;
			public readonly Placement[] Layout;
			public MenuPage(MarkingMenuItem[] items, Vector2 origin)
			{
				Items = items; Origin = origin;
				Layout = new Placement[items.Length];
				for (int i = 0; i < items.Length; i++) Layout[i] = new Placement { Position = items[i].Position, Degree = items[i].Degree, Size = items[i].ItemRectTransform.rect.width };
			}
		}
		private GameObject inputBlocker;
		private MarkingMenuItem backItem;
		private ArcChart openedChart;
		private bool keepOpen;
		private int consumedFrame = -1;

		private bool isOn = false;
		private void Awake()
		{
			Instance = this;
		}
		private void Update()
		{
			var mouse = Mouse.current;
			if (mouse == null) return;
			var keyboard = Keyboard.current;
			bool dialogOpen = AdeDialogManager.Instance && AdeDialogManager.Instance.Opening.childCount > 0;
			if (isOn && (dialogOpen
				|| openedChart != ArcGameplayManager.Instance.Chart))
			{
				Exit();
				return;
			}
			if (isOn && keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
			{
				Exit();
				return;
			}
			if (mouse.rightButton.wasPressedThisFrame)
			{
				if (isOn) Exit();
				else if (!dialogOpen && PointerOverChart())
					Enter();
				return;
			}
			if (!isOn) return;
			if (keepOpen)
			{
				if (keyboard != null && keyboard.backspaceKey.wasPressedThisFrame) ReturnParentMenu();
				else if (verticalStyle) CheckVertical();
				return;
			}
			if (!mouse.rightButton.isPressed)
			{
				// Only the exact opening point is neutral. A one-pixel motion
				// followed by release may confirm the tile even in the same frame.
				var target = GridPointerArmed ? PointerTarget() : null;
				var selected = target ? target.GetComponentInParent<MarkingMenuItem>() : null;
				if (verticalStyle ? VerticalPageDepth(selected) < 0 : shownItems.Count == 0 || System.Array.IndexOf(shownItems.Peek().Items, selected) < 0) selected = null;
				if (gridStyle && !CanGridPointerSelect(selected)) selected = null;
				Exit();
				if (selected) selected.OnConfirmed.Invoke();
			}
			else Check();
		}

		private void LateUpdate()
		{
			UpdateGridBackdropRelease();
			// Retain the raycast shield through the dismissal click, including its release.
			if (!isOn && inputBlocker && consumedFrame != Time.frameCount
				&& (Mouse.current == null || !Mouse.current.leftButton.isPressed))
				inputBlocker.SetActive(false);
		}

		private void OnApplicationFocus(bool focused)
		{
			if (!focused) Exit();
		}

		private void OnDisable()
		{
			Exit();
			if (inputBlocker) inputBlocker.SetActive(false);
		}

		private void OnDestroy()
		{
			if (inputBlocker) Destroy(inputBlocker);
			DestroyGridBackdrop();
			foreach (var panel in menuPanels) if (panel) Destroy(panel);
			if (backItem) Destroy(backItem.gameObject);
			if (Instance == this) Instance = null;
		}

		public void Enter()
		{
			if (isOn) return;
			var items = GetCurrentMenuItems();
			if (items.Length == 0) return;
			var preference = ArcadeComposeManager.Instance.ArcadePreference;
			menuLayout = preference.MenuLayout;
			keepOpen = verticalStyle && preference.KeepContextMenuOpen;
			openedChart = ArcGameplayManager.Instance.Chart;
			CreateInputBlocker();
			inputBlocker.SetActive(true);
			EventSystem.current.SetSelectedGameObject(null);
			isOn = true;
			Line.Enable = !verticalStyle;
			if (!verticalStyle) Line.AddJoint();
			if (gridStyle) BeginGridBackdrop();
			ShowAt(InputExtension.scaledMousePosition, items);
		}

		private void ResetGridPointerGate()
		{
			gridPointerOrigin = Mouse.current == null ? Vector2.zero : Mouse.current.position.ReadValue();
		}

		private static bool PointerOverChart()
		{
			var target = PointerTarget();
			return target && target.GetComponentInParent<AdeGameplayContentInputHandler>();
		}

		private static GameObject PointerTarget()
		{
			// Raycast this position rather than using the previous frame's hover state.
			var pointer = new PointerEventData(EventSystem.current) { position = Mouse.current.position.ReadValue() };
			var hits = new List<RaycastResult>();
			EventSystem.current.RaycastAll(pointer, hits);
			return hits.Count > 0 ? hits[0].gameObject : null;
		}

		// Closing never confirms a highlighted item. Confirmation is an explicit action.
		public void Exit()
		{
			if (!isOn) return;
			consumedFrame = Time.frameCount;
			isOn = false;
			Line.Enable = false;
			foreach (var page in shownItems)
				foreach (var item in page.Items)
					item.Hide();
			shownItems.Clear();
			foreach (var parent in parentItems) parent.Expanded = false;
			parentItems.Clear();
			if (backItem) backItem.Hide();
			openedChart = null;
			ScheduleGridBackdropRelease();
			foreach (var panel in menuPanels) if (panel) panel.SetActive(false);
		}

		public void ClickItem(MarkingMenuItem item)
		{
			if (!isOn || !keepOpen) return;
			if (verticalStyle)
			{
				int depth = VerticalPageDepth(item);
				if (depth < 0) return;
				if (item.KeepsMenuOpen)
				{
					CloseVerticalSubMenus(depth);
					item.OnConfirmed.Invoke();
					foreach (var page in shownItems)
						foreach (var shown in page.Items) shown.RefreshVerticalState();
					return;
				}
				if (item.HasVerticalSubMenu && !item.ClickConfirms)
				{
					// Hover usually opened it already; a click only makes sure it is open.
					if (depth >= parentItems.Count || parentItems[depth] != item)
					{
						CloseVerticalSubMenus(depth);
						ShowVerticalSubMenu(item);
					}
					return;
				}
				CloseVerticalSubMenus(depth);
			}
			else
			{
				if (item == backItem) { ReturnParentMenu(); return; }
				if (System.Array.IndexOf(shownItems.Peek().Items, item) < 0) return;
				if (item.HasSubMenu && !item.MenuSubmenuEmpty && item.SubItems.Length > 0)
				{
					var children = PrepareSubMenu(item, item.SubItems);
					if (children.Length == 0) return;
					parentItems.Add(item);
					ShowSubMenu(children);
					ShowBackItem(item);
					return;
				}
			}
			// Arc/ArcTap parents select a creation mode. Defer that until a leaf is chosen,
			// so browsing a submenu and cancelling cannot change the current tool.
			var parents = parentItems.ToArray();
			Exit();
			foreach (var parent in parents) parent.OnConfirmed.Invoke();
			item.OnConfirmed.Invoke();
		}

		private void CreateInputBlocker()
		{
			if (inputBlocker) return;
			var root = ArcadeComposeManager.Instance.EditorCanvas.GetComponent<Canvas>();
			inputBlocker = new GameObject("ContextMenuInputBlocker", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(Image), typeof(Button));
			inputBlocker.layer = root.gameObject.layer;
			var rect = (RectTransform)inputBlocker.transform;
			rect.SetParent(root.transform, false);
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = Vector2.one;
			rect.offsetMin = rect.offsetMax = Vector2.zero;
			var canvas = inputBlocker.GetComponent<Canvas>();
			canvas.overrideSorting = true;
			canvas.sortingLayerID = root.sortingLayerID;
			canvas.sortingOrder = MenuSortingOrder - 1;
			var image = inputBlocker.GetComponent<Image>();
			image.color = Color.clear;
			var button = inputBlocker.GetComponent<Button>();
			button.targetGraphic = image;
			button.transition = Selectable.Transition.None;
			button.navigation = new Navigation { mode = Navigation.Mode.None };
			button.onClick.AddListener(Exit);
		}

		private void ShowBackItem(MarkingMenuItem template)
		{
			if (!backItem)
			{
				backItem = Instantiate(template, template.transform.parent);
				backItem.name = "ContextMenuBack";
				backItem.StartupText = "返回";
				backItem.HasSubMenu = false;
				backItem.OnConfirmed = new UnityEvent();
				backItem.OnHangOver = new UnityEvent();
				backItem.SubItems = System.Array.Empty<MarkingMenuItem>();
				backItem.Text = backItem.StartupText;
			}
			backItem.Position = template.Position;
			backItem.SetIcon("back");
			backItem.Show(verticalStyle ? ContextMenuLayout.Vertical : ContextMenuLayout.Circular);
		}

		public void Check()
		{
			if (verticalStyle)
			{
				CheckVertical();
				return;
			}
			if (!GridPointerArmed || shownItems.Count == 0) return;
			foreach (var item in shownItems.Peek().Items)
			{
				if (item.PointerHangOver)
				{
					if (item.HasSubMenu && !item.MenuSubmenuEmpty)
					{
						// Both marking menus use the same dwell clock. Only verify
						// the live grid hit when a submenu is ready, rather than
						// allocating and raycasting on every held-button frame.
						if (gridStyle)
						{
							var target = PointerTarget();
							if (!target || target.GetComponentInParent<MarkingMenuItem>() != item) continue;
						}
						var children = PrepareSubMenu(item, item.SubItems);
						if (children.Length == 0) return;
						item.OnHangOver.Invoke();
						item.OnConfirmed.Invoke();
						ShowSubMenu(children);
						return;
					}
				};
			}
		}
		private void CheckVertical()
		{
			int depth = shownItems.Count - 1;
			foreach (var page in shownItems)
			{
				foreach (var item in page.Items)
				{
					if (!item.PointerHangOver) continue;
					if (depth < parentItems.Count && parentItems[depth] == item) return;
					CloseVerticalSubMenus(depth);
					if (item.HasVerticalSubMenu)
					{
						var children = PrepareSubMenu(item, item.VerticalSubItems ?? item.SubItems);
						if (children.Length == 0) return;
						// Click mode defers parent confirmation until a leaf is chosen (see ClickItem).
						if (!keepOpen)
						{
							item.OnHangOver.Invoke();
							item.OnConfirmed.Invoke();
						}
						ShowVerticalSubMenu(item, children);
					}
					return;
				}
				depth--;
			}
		}
		private int VerticalPageDepth(MarkingMenuItem item)
		{
			int depth = shownItems.Count - 1;
			foreach (var page in shownItems)
			{
				if (System.Array.IndexOf(page.Items, item) >= 0) return depth;
				depth--;
			}
			return -1;
		}
		private void ShowVerticalSubMenu(MarkingMenuItem parent, MarkingMenuItem[] children = null)
		{
			children ??= PrepareSubMenu(parent, parent.VerticalSubItems ?? parent.SubItems);
			if (children.Length == 0) return;
			parentItems.Add(parent);
			parent.Expanded = true;
			ShowVerticalPage(Vector2.zero, children, parent);
		}
		// Closes the cascaded submenus opened from the page at this depth.
		private void CloseVerticalSubMenus(int depth)
		{
			while (shownItems.Count > depth + 1)
			{
				foreach (var item in shownItems.Pop().Items) item.Hide();
				menuPanels[shownItems.Count].SetActive(false);
				var parent = parentItems[parentItems.Count - 1];
				parent.Expanded = false;
				parentItems.RemoveAt(parentItems.Count - 1);
			}
		}
		public void ShowSubMenu(MarkingMenuItem[] items, float from = 0, float to = 360)
		{
			if (!verticalStyle) Line.AddJoint();
			var parent = shownItems.Peek().Items;
			foreach (var item in parent) item.Hide();
			if (backItem) backItem.Hide();
			ShowAt(InputExtension.scaledMousePosition, items, from, to);
		}
		public void ReturnParentMenu()
		{
			if (!isOn || shownItems.Count <= 1) return;
			consumedFrame = Time.frameCount;
			if (verticalStyle)
			{
				CloseVerticalSubMenus(shownItems.Count - 2);
				return;
			}
			foreach (var item in shownItems.Pop().Items) item.Hide();
			var page = shownItems.Peek();
			for (int i = 0; i < page.Items.Length; i++)
			{
				page.Items[i].Show(menuLayout);
				if (gridStyle) page.Items[i].SetGridSize(page.Layout[i].Size);
				page.Items[i].Position = page.Layout[i].Position;
				page.Items[i].Degree = page.Layout[i].Degree;
			}
			if (gridStyle) ResetGridPointerGate();
			if (!verticalStyle) Line.RemoveLastJoint();
			if (parentItems.Count > 0) parentItems.RemoveAt(parentItems.Count - 1);
			if (parentItems.Count > 0) ShowBackItem(parentItems[parentItems.Count - 1]);
			else if (backItem) backItem.Hide();
		}
	}
}
