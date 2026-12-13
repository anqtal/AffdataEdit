using Unity.Collections;
using UnityEngine;

namespace Arcade.Gameplay
{
    public sealed partial class ArcNoteRenderer
    {
        // Equal priorities and equal model depths have no secondary key. Their visible order depends on the swaps
        // made by the mobile sprite queue, including the transition at 31 commands.
        private static bool QueueLess(SortKey a, SortKey b)
        {
            if (a.LayerValue != b.LayerValue) return a.LayerValue < b.LayerValue;
            if (a.ArcGroup != b.ArcGroup) return a.ArcGroup < b.ArcGroup;
            return a.ArcTapModel ? a.Distance > b.Distance : a.Order < b.Order;
        }

        private static void Swap(NativeArray<SortKey> keys, int a, int b)
        {
            var value = keys[a];
            keys[a] = keys[b];
            keys[b] = value;
        }

        // Sort the pivot samples in place. Equal samples keep their relative order.
        private static bool OrderPair(NativeArray<SortKey> keys, int a, int b)
        {
            if (!QueueLess(keys[b], keys[a])) return false;
            Swap(keys, a, b);
            return true;
        }

        private static bool OrderPivot(NativeArray<SortKey> keys, int first, int middle, int last)
        {
            if (last - first + 1 < 1000)
            {
                bool changed = OrderPair(keys, first, middle);
                if (OrderPair(keys, middle, last))
                {
                    OrderPair(keys, first, middle);
                    changed = true;
                }
                return changed;
            }
            int quarter = (last - first + 1) / 4;
            FixedList32Bytes<int> samples = default;
            samples.Add(first);
            samples.Add(first + quarter);
            samples.Add(middle);
            samples.Add(middle + quarter);
            samples.Add(last);
            bool swapped = false;
            for (int i = 1; i <= 4; i++)
            {
                int right = samples[i];
                for (int j = i - 1; j >= 0 && OrderPair(keys, samples[j], right); j--)
                {
                    right = samples[j];
                    swapped = true;
                }
            }
            return swapped;
        }

        private static bool InsertionSort(NativeArray<SortKey> keys, int first, int end, bool limited)
        {
            if (end - first <= 1) return true;
            int moved = 0;
            for (int i = first + 1; i < end; i++)
            {
                var value = keys[i];
                if (!QueueLess(value, keys[i - 1])) continue;
                int j = i;
                do { keys[j] = keys[j - 1]; j--; }
                while (j > first && QueueLess(value, keys[j - 1]));
                keys[j] = value;
                // The first three entries seed the insertion run and don't count toward the limit.
                if (limited && i >= first + 3 && ++moved == 8) return i + 1 == end;
            }
            return true;
        }

        // The pivot is the minimum. Move all equivalent entries to the front and skip them.
        private static int SkipMinimum(NativeArray<SortKey> keys, int first, int end)
        {
            var pivot = keys[first];
            int left = first + 1, right = end - 1;
            if (!QueueLess(pivot, keys[right]))
            {
                while (left < right && !QueueLess(pivot, keys[left])) left++;
                if (left == right) return end;
                Swap(keys, left++, right);
            }
            while (left < right)
            {
                while (!QueueLess(pivot, keys[left])) left++;
                do { right--; } while (QueueLess(pivot, keys[right]));
                if (left >= right) break;
                Swap(keys, left++, right);
            }
            return left;
        }

        private static void SortNativeQueue(NativeArray<SortKey> keys, int count)
        {
            if (count < 2) return;
            // Process the smaller partition first. At most log2(count) ranges are pending.
            FixedList512Bytes<Vector2Int> pending = default;
            int first = 0, end = count;
            while (true)
            {
                while (end - first > 30)
                {
                    int pivot = first + (end - first) / 2, right = end - 1;
                    bool swapped = OrderPivot(keys, first, pivot, right);
                    if (!QueueLess(keys[first], keys[pivot]))
                    {
                        do { right--; } while (right > first && !QueueLess(keys[right], keys[pivot]));
                        if (right == first)
                        {
                            first = SkipMinimum(keys, first, end);
                            continue;
                        }
                        Swap(keys, first, right);
                        swapped = true;
                    }
                    int left = first + 1;
                    while (left < right)
                    {
                        while (QueueLess(keys[left], keys[pivot])) left++;
                        do { right--; } while (!QueueLess(keys[right], keys[pivot]));
                        if (left > right) break;
                        Swap(keys, left, right);
                        if (left == pivot) pivot = right;
                        left++;
                        swapped = true;
                    }
                    if (left != pivot && QueueLess(keys[pivot], keys[left]))
                    {
                        Swap(keys, left, pivot);
                        swapped = true;
                    }
                    if (!swapped)
                    {
                        bool leftDone = InsertionSort(keys, first, left, true);
                        bool rightDone = InsertionSort(keys, left + 1, end, true);
                        if (leftDone) first = left + 1;
                        if (rightDone) end = left;
                        if (leftDone || rightDone) continue;
                    }
                    if (left - first < end - left)
                    {
                        pending.Add(new Vector2Int(left + 1, end));
                        end = left;
                    }
                    else
                    {
                        pending.Add(new Vector2Int(first, left));
                        first = left + 1;
                    }
                }
                InsertionSort(keys, first, end, false);
                if (pending.IsEmpty) return;
                var next = pending[pending.Length - 1];
                pending.Length--;
                first = next.x;
                end = next.y;
            }
        }
    }
}
