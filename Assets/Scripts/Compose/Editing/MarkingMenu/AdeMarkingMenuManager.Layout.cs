using System.Collections.Generic;
using Arcade.Compose.MarkingMenu;
using Arcade.Util.UnityExtension;
using UnityEngine;
using UnityEngine.UI;
using Arcade.Compose.Operation;

namespace Arcade.Compose
{
	public partial class AdeMarkingMenuManager
	{
		private readonly List<GameObject> menuPanels = new List<GameObject>();
        private MarkingMenuItem[] ringArcTapItems;

        private MarkingMenuItem[] ArrangeRingItems(MarkingMenuItem[] items)
        {
            var create = AdeClickToCreate.Instance;
            if (!create) return items;
            var list = new List<MarkingMenuItem>();
            foreach (var item in items)
            {
                if (create.ClickToCreateItems.Length > 7 && item == create.ClickToCreateItems[7]) continue;
                if (item == create.ClickToCreateItems[4])
                {
                    if (ringArcTapItems == null)
                    {
                        ringArcTapItems = new[] { CloneVerticalItem(item, "RingSingleArcTap", "单Arctap"), CloneVerticalItem(item, "RingArcTap", "Arctap") };
                        for (int i = 0; i < 2; i++)
                        {
                            var mode = i == 0 ? ClickToCreateArctapMode.Single : ClickToCreateArctapMode.OnArc;
                            ringArcTapItems[i].OnConfirmed.AddListener(() => { create.SetClickToCreateMode(ClickToCreateMode.ArcTap); create.SetClickToCreateArctapMode(mode); });
                        }
                    }
                    list.AddRange(ringArcTapItems);
                }
                else if (item.name == "ArcType" && System.Array.Exists(items, n => n.name == "S")) list.AddRange(item.SubItems);
                else list.Add(item);
            }
            string[] curveNames = { "S", "SI", "SO", "B", "SOSO", "SOSI", "SISO", "SISI" };
            if (list.Count == 10 && System.Array.TrueForAll(curveNames, name => list.Exists(item => item.name == name)))
            {
                var sides = list.FindAll(item => System.Array.IndexOf(curveNames, item.name) < 0);
                var ordered = new List<MarkingMenuItem> { sides[0] };
                for (int i = 0; i < curveNames.Length; i++)
                {
                    if (i == 4) ordered.Add(sides[1]);
                    ordered.Add(list.Find(item => item.name == curveNames[i]));
                }
                return ordered.ToArray();
            }
            return list.ToArray();
        }

		private static float GetRingRadius(MarkingMenuItem[] items, Vector2[] directions)
		{
			return GetNonOverlappingScale(items, directions, .72f * (50 + 12 * Mathf.Max(6, items.Length)));
        }

        private static float GetNonOverlappingScale(MarkingMenuItem[] items, Vector2[] directions, float radius)
        {
            const float gap = 8;
			// Enlarge the whole ring to fit the actual button bounds.
			for (int i = 0; i < items.Length; i++)
			{
				for (int j = 0; j < i; j++)
				{
					Vector2 delta = directions[i] - directions[j];
					Vector2 size = (items[i].ItemRectTransform.rect.size + items[j].ItemRectTransform.rect.size) / 2;
					float horizontal = Mathf.Abs(delta.x) > .0001f ? (size.x + gap) / Mathf.Abs(delta.x) : float.PositiveInfinity;
					float vertical = Mathf.Abs(delta.y) > .0001f ? (size.y + gap) / Mathf.Abs(delta.y) : float.PositiveInfinity;
					radius = Mathf.Max(radius, Mathf.Min(horizontal, vertical));
				}
			}
			return radius;
		}

        private static float RingLayoutCost(MarkingMenuItem[] items, Vector2[] directions)
        {
            float radius = GetRingRadius(items, directions);
            float cost = radius * radius;
            // Break ties between several equally tight pairs, so both can improve.
            for (int i = 0; i < items.Length; i++) for (int j = 0; j < i; j++)
            {
                Vector2 delta = directions[i] - directions[j];
                Vector2 size = (items[i].ItemRectTransform.rect.size + items[j].ItemRectTransform.rect.size) / 2;
                float x = Mathf.Abs(delta.x) > .0001f ? (size.x + 8) / Mathf.Abs(delta.x) : float.PositiveInfinity;
                float y = Mathf.Abs(delta.y) > .0001f ? (size.y + 8) / Mathf.Abs(delta.y) : float.PositiveInfinity;
                float needed = Mathf.Min(x, y);
                cost += .001f * needed * needed;
            }
            return cost;
        }

        private static void BalanceRingSpacing(MarkingMenuItem[] items, Vector2[] directions, float degreeDelta)
        {
            var original = new float[items.Length];
            for (int i = 0; i < items.Length; i++) original[i] = items[i].Degree;
            float limit = Mathf.Min(12, Mathf.Abs(degreeDelta) * .28f);
            float cost = RingLayoutCost(items, directions);
            for (int pass = 0; pass < 16; pass++)
            {
                float step = pass < 8 ? 2 : pass < 12 ? 1 : .25f;
                // Move mirrored pairs together, using exactly the visible item count.
                int slots = items.Length;
                for (int i = 1; i * 2 < slots; i++)
                {
                    if (Mathf.Abs(Mathf.Cos(original[i] * Mathf.Deg2Rad)) < .0001f) continue;
                    int partner = slots - i;
                    if (partner >= items.Length) continue;
                    float oldDegree = items[i].Degree, bestDegree = oldDegree;
                    Vector2 bestDirection = directions[i], bestPartnerDirection = directions[partner];
                    float bestCost = cost, oldRadius = GetRingRadius(items, directions);
                    for (int sign = -1; sign <= 1; sign += 2)
                    {
                        float degree = Mathf.Clamp(oldDegree + sign * step, original[i] - limit, original[i] + limit);
                        float partnerDegree = original[partner] - (degree - original[i]);
                        directions[i] = new Vector2(Mathf.Cos(degree * Mathf.Deg2Rad), Mathf.Sin(degree * Mathf.Deg2Rad));
                        directions[partner] = new Vector2(Mathf.Cos(partnerDegree * Mathf.Deg2Rad), Mathf.Sin(partnerDegree * Mathf.Deg2Rad));
                        float candidate = RingLayoutCost(items, directions);
                        if (candidate < bestCost && GetRingRadius(items, directions) <= oldRadius)
                        {
                            bestCost = candidate; bestDegree = degree;
                            bestDirection = directions[i]; bestPartnerDirection = directions[partner];
                        }
                    }
                    directions[i] = bestDirection; directions[partner] = bestPartnerDirection;
                    items[i].Degree = bestDegree;
                    items[partner].Degree = original[partner] - (bestDegree - original[i]);
                    cost = bestCost;
                }
            }
        }

		public void ShowAt(Vector2 position, MarkingMenuItem[] items, float from = 0, float to = 360)
		{
			if (verticalStyle)
			{
				ShowVerticalPage(position, items, null);
				return;
			}
			if (gridStyle)
			{
				ShowGridPage(position, items);
				return;
			}
			int itemCount = items.Length;
			if (itemCount == 0) return;
            // Every visible action occupies one slot; odd menus have no empty slot.
            int slots = itemCount;
            float degreeDelta = -(to - from) / slots;
            var directions = new Vector2[itemCount];
            for (int i = 0; i < itemCount; ++i)
            {
                float degree = from + degreeDelta * i + (itemCount > 4 ? 180 : 0);
                directions[i] = new Vector2(Mathf.Cos(degree * Mathf.Deg2Rad), Mathf.Sin(degree * Mathf.Deg2Rad));
                items[i].Show(menuLayout);
                items[i].Degree = degree;
            }
            float radius = GetRingRadius(items, directions);
            if (itemCount > 2 && Mathf.Approximately(to - from, 360))
            {
                BalanceRingSpacing(items, directions, degreeDelta);
                radius = GetRingRadius(items, directions);
            }
            for (int i = 0; i < itemCount; ++i)
                items[i].Position = position + radius * directions[i];
            shownItems.Push(new MenuPage(items, position));
        }
		public void ShowSubMenuAt(Vector2 position, MarkingMenuItem[] items, float from = 0, float to = 360)
		{
			if (verticalStyle)
			{
				ShowVerticalPage(position, items, null);
				return;
			}
			if (gridStyle)
			{
				ShowGridPage(position, items);
				return;
			}
            int itemCount = items.Length;
            if (itemCount == 0) return;
            float degreeDelta = (to - from) / Mathf.Max(1, itemCount - 1);
            var offsets = new Vector2[itemCount];
            for (int i = 0; i < itemCount; ++i)
            {
                float degree = from + degreeDelta * i;
                float length = .85f * MathfExtension.EvaluateEllipse(degree, 180, 100);
                items[i].Show(menuLayout);
                offsets[i] = new Vector2(length * Mathf.Cos(degree * Mathf.Deg2Rad), length * Mathf.Sin(degree * Mathf.Deg2Rad));
                items[i].Degree = degree;
            }
            float fit = GetNonOverlappingScale(items, offsets, 1);
            for (int i = 0; i < itemCount; ++i)
                items[i].Position = position + fit * offsets[i];
			shownItems.Push(new MenuPage(items, position));
		}
        private void ShowGridPage(Vector2 origin, MarkingMenuItem[] items)
        {
            if (items.Length == 0) return;
            float preferredSize = 96;
            foreach (var item in items)
            {
                item.Show(ContextMenuLayout.Grid);
                preferredSize = Mathf.Max(preferredSize, item.GridPreferredSize);
            }
            var positions = CalculateGridTilePositions(GetMenuBounds(ArcadeComposeManager.Instance),
                origin, items.Length, preferredSize, out float size);
            for (int i = 0; i < items.Length; i++)
            {
                items[i].SetGridSize(size);
                items[i].Position = positions[i];
                items[i].Degree = 0;
            }
            shownItems.Push(new MenuPage(items, origin));
            ResetGridPointerGate();
        }

        // A compact, odd-sized grid is centred on its empty origin cell. Populate
        // nearby opposite slots first, then assign menu items in row-major order.
        private static List<Vector2Int> BalancedGridSlots(int columns, int rows, int count)
        {
            var pairs = new List<Vector2Int>();
            for (int y = 0; y <= rows / 2; y++)
                for (int x = -columns / 2; x <= columns / 2; x++)
                    if (y > 0 || x > 0) pairs.Add(new Vector2Int(x, y));

            pairs.Sort((a, b) =>
            {
                int distance = a.sqrMagnitude.CompareTo(b.sqrMagnitude);
                if (distance != 0) return distance;
                // Prefer left/right when there are only two actions.
                int direction = a.y.CompareTo(b.y);
                return direction != 0 ? direction : a.x.CompareTo(b.x);
            });
            var slots = new List<Vector2Int>(count);
            for (int i = 0; i < count / 2; i++)
            {
                slots.Add(pairs[i]);
                slots.Add(-pairs[i]);
            }
            if (count % 2 != 0) slots.Add(pairs[count / 2]);
            slots.Sort((a, b) =>
            {
                int row = b.y.CompareTo(a.y);
                return row != 0 ? row : a.x.CompareTo(b.x);
            });
            return slots;
        }

        internal static Vector2[] CalculateGridTilePositions(Rect bounds, Vector2 origin,
            int count, float preferredSize, out float size)
        {
            size = 0;
            if (count <= 0) return System.Array.Empty<Vector2>();

            // 3x3 for up to eight choices; then 5x3, 5x5, 7x5, etc.
            int preferredColumns = 3, preferredRows = 3;
            while (preferredColumns * preferredRows - 1 < count)
            {
                if (preferredColumns <= preferredRows) preferredColumns += 2;
                else preferredRows += 2;
            }

            float gap = Mathf.Max(0, Mathf.Min(8, Mathf.Min(bounds.width, bounds.height) / (2 * (count + 1))));
            int minX = 0, maxX = 0, minY = 0, maxY = 0;
            int bestColumns = 0, bestRows = 0;
            float bestSize = -1;
            List<Vector2Int> bestSlots = null;

            void Consider(int columns, int rows)
            {
                var slots = BalancedGridSlots(columns, rows, count);
                // Include the unoccupied centre cell in the extent.
                int x0 = 0, x1 = 0, y0 = 0, y1 = 0;
                foreach (var slot in slots)
                {
                    x0 = Mathf.Min(x0, slot.x); x1 = Mathf.Max(x1, slot.x);
                    y0 = Mathf.Min(y0, slot.y); y1 = Mathf.Max(y1, slot.y);
                }
                int usedColumns = x1 - x0 + 1, usedRows = y1 - y0 + 1;
                float fit = Mathf.Max(0, Mathf.Min(preferredSize,
                    (bounds.width - gap * (usedColumns - 1)) / usedColumns,
                    (bounds.height - gap * (usedRows - 1)) / usedRows));
                int cost = Mathf.Abs(columns - preferredColumns) + Mathf.Abs(rows - preferredRows);
                int bestCost = Mathf.Abs(bestColumns - preferredColumns) + Mathf.Abs(bestRows - preferredRows);
                if (fit < bestSize || (Mathf.Approximately(fit, bestSize) && cost >= bestCost)) return;
                bestSize = fit;
                bestColumns = columns;
                bestRows = rows;
                bestSlots = slots;
                minX = x0; maxX = x1; minY = y0; maxY = y1;
            }

            Consider(preferredColumns, preferredRows);
            // Preserve the installed layout: adjust aspect ratio only if the
            // entire chart area is too small, never based on the click location.
            if (bestSize < preferredSize)
            {
                for (int columns = 1; columns <= count + 2; columns += 2)
                {
                    int rows = Mathf.CeilToInt((float)(count + 1) / columns);
                    if (rows % 2 == 0) rows++;
                    Consider(columns, rows);
                }
            }

            size = bestSize;
            float pitch = size + gap;
            float half = size / 2;
            // The shape and size are fixed for the available area and item
            // count. Translate the entire grid when a HUD edge would clip it.
            float centreXMin = bounds.xMin - minX * pitch + half;
            float centreXMax = bounds.xMax - maxX * pitch - half;
            float centreYMin = bounds.yMin - minY * pitch + half;
            float centreYMax = bounds.yMax - maxY * pitch - half;
            var centre = new Vector2(
                Mathf.Clamp(origin.x, centreXMin, Mathf.Max(centreXMin, centreXMax)),
                Mathf.Clamp(origin.y, centreYMin, Mathf.Max(centreYMin, centreYMax)));

            var positions = new Vector2[count];
            for (int i = 0; i < count; i++)
                positions[i] = centre + (Vector2)bestSlots[i] * pitch;
            return positions;
        }

		private void ShowVerticalPage(Vector2 origin, MarkingMenuItem[] items, MarkingMenuItem parent)
		{
			int depth = shownItems.Count;
			foreach (var item in items) item.Show(ContextMenuLayout.Vertical, depth);
			LayoutVerticalMenu(depth, origin, items, parent);
			shownItems.Push(new MenuPage(items, origin));
		}
        internal static Rect GetMenuBounds(ArcadeComposeManager compose)
        {
            var canvas = compose.EditorCanvas;
            var bounds = new Rect(Vector2.zero, canvas.rect.size);
            var corners = new Vector3[4];
            Rect Bar(RectTransform bar)
            {
                if (!bar || !bar.gameObject.activeInHierarchy) return Rect.zero;
                bar.GetWorldCorners(corners);
                var min = (Vector2)canvas.InverseTransformPoint(corners[0]) - canvas.rect.min;
                var max = (Vector2)canvas.InverseTransformPoint(corners[2]) - canvas.rect.min;
                return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            }
            var left = Bar(compose.LeftBarView); var right = Bar(compose.RightBarView);
            var bottom = Bar(compose.BottomBarView); var top = Bar(compose.TopBarView);
            if (left.width > 0) bounds.xMin = Mathf.Clamp(left.xMax, bounds.xMin, bounds.xMax);
            if (right.width > 0) bounds.xMax = Mathf.Clamp(right.xMin, bounds.xMin, bounds.xMax);
            if (bottom.height > 0) bounds.yMin = Mathf.Clamp(bottom.yMax, bounds.yMin, bounds.yMax);
            if (top.height > 0) bounds.yMax = Mathf.Clamp(top.yMin, bounds.yMin, bounds.yMax);
            return bounds;
        }
		private void LayoutVerticalMenu(int depth, Vector2 origin, MarkingMenuItem[] items, MarkingMenuItem parent)
		{
			if (items.Length == 0) return;
			const float padding = 0, rowSpacing = 0;
            // Consecutive numbered columns form a row; a positive width reserves a submenu button.
            var rows = new List<List<MarkingMenuItem>>();
            for (int i = 0; i < items.Length; i++)
            {
                var row = new List<MarkingMenuItem> { items[i] };
                if (items[i].VerticalColumn == 1)
                    while (i + 1 < items.Length && items[i + 1].VerticalColumn == row.Count + 1)
                        row.Add(items[++i]);
                rows.Add(row);
            }
            float width = 260, height = 60;
            foreach (var row in rows)
            {
                float fixedWidth = 0, flexibleWidth = 0;
                int flexibleCount = 0;
                foreach (var item in row)
                {
                    if (row.Count > 1 && item.VerticalWidth > 0) fixedWidth += item.VerticalWidth;
                    else { flexibleCount++; flexibleWidth = Mathf.Max(flexibleWidth, item.ItemRectTransform.rect.width); }
                    height = Mathf.Max(height, item.ItemRectTransform.rect.height);
                }
                width = Mathf.Max(width, fixedWidth + flexibleCount * flexibleWidth);
            }
			int count = rows.Count;
            var available = GetMenuBounds(ArcadeComposeManager.Instance);
            width = Mathf.Min(width, available.width);
            height = Mathf.Min(height, available.height / count);
			Vector2 size = new Vector2(width + padding * 2, height * count + rowSpacing * (count - 1) + padding * 2);
			Vector2 topLeft = origin + new Vector2(8, -8);
			if (parent)
			{
				// Cascade beside the parent row: to the right when it fits, otherwise to the left.
				var parentPanel = (RectTransform)menuPanels[depth - 1].transform;
				float left = parentPanel.anchoredPosition.x, right = left + parentPanel.sizeDelta.x;
				topLeft.x = right + size.x <= available.xMax - padding ? right : left - size.x;
				topLeft.y = parent.Position.y + parent.ItemRectTransform.rect.height / 2 + padding;
			}
			topLeft.x = Mathf.Clamp(topLeft.x, available.xMin + padding, Mathf.Max(available.xMin + padding, available.xMax - size.x - padding));
			topLeft.y = Mathf.Clamp(topLeft.y, Mathf.Min(available.yMin + size.y + padding, available.yMax - padding), available.yMax - padding);
            for (int row = 0; row < count; row++)
            {
                var columns = rows[row];
                float fixedWidth = 0;
                int flexibleCount = 0;
                foreach (var item in columns)
                    if (columns.Count > 1 && item.VerticalWidth > 0) fixedWidth += item.VerticalWidth;
                    else flexibleCount++;
                float flexibleWidth = flexibleCount > 0 ? (width - fixedWidth) / flexibleCount : 0;
                float y = -padding - height * (row + .5f) - rowSpacing * row;
                int corners = (row == 0 ? 3 : 0) | (row == count - 1 ? 12 : 0);
                float x = padding;
                for (int column = 0; column < columns.Count; column++)
                {
                    var item = columns[column];
                    float cellWidth = columns.Count > 1 && item.VerticalWidth > 0 ? item.VerticalWidth : flexibleWidth;
                    int cellCorners = corners & ((column == 0 ? 5 : 0) | (column == columns.Count - 1 ? 10 : 0));
                    item.SetRowSize(cellWidth, height, row < count - 1, cellCorners);
                    item.Position = topLeft + new Vector2(x + cellWidth / 2, y);
                    x += cellWidth;
                }
            }
			var root = ArcadeComposeManager.Instance.EditorCanvas;
			while (menuPanels.Count <= depth)
			{
				var panel = new GameObject("VerticalContextMenuPanel", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(Image), typeof(Shadow));
				panel.layer = root.gameObject.layer;
				panel.transform.SetParent(root, false);
				var canvas = panel.GetComponent<Canvas>();
				canvas.overrideSorting = true;
				canvas.sortingLayerID = items[0].GetComponent<Canvas>().sortingLayerID;
				canvas.sortingOrder = MenuSortingOrder + menuPanels.Count * 2;
				menuPanels.Add(panel);
			}
			var menuPanel = menuPanels[depth];
			var rect = (RectTransform)menuPanel.transform;
			rect.anchorMin = rect.anchorMax = Vector2.zero;
			rect.pivot = new Vector2(0, 1);
			rect.anchoredPosition = topLeft;
			rect.sizeDelta = size;
			var background = menuPanel.GetComponent<Image>();
			background.sprite = AdeUiTheme.VerticalContextMenuSurface;
			background.type = Image.Type.Sliced;
			background.color = Color.white;
			var shadow = menuPanel.GetComponent<Shadow>();
			shadow.effectColor = new Color(0, 0, 0, AdeUiTheme.Dark ? .24f : .12f);
			shadow.effectDistance = new Vector2(0, -2);
			menuPanel.SetActive(true);
		}
	}
}
