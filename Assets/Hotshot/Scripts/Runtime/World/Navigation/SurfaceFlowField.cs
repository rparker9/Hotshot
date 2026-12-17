using UnityEngine;

namespace Hotshot.World
{
    /// <summary>
    /// How far every node of a SurfaceGrid is from one target node, along crawls and drops: a flow field. Something
    /// on any node finds its way by stepping to the neighbour that's nearer (Next). Searched backwards from the target
    /// (Dijkstra), so one field serves everything heading for the same target.
    ///
    /// Compute can stop early once a given node is settled: everything between it and the target is then known, which
    /// is all one follower needs. Pass -1 to fill the whole grid (a field shared by a group).
    ///
    /// Costs (m): a crawl is its length; a drop counts for a quarter of its height (falling is quick).
    /// Nodes with less clearance than asked for are left out, so a big creature's field goes round tight spots.
    /// </summary>
    public sealed class SurfaceFlowField
    {
        private const float DropCost = 0.25f;

        public SurfaceGrid Grid { get; }
        /// <summary>The node it leads to, or -1 before the first Compute.</summary>
        public int Target { get; private set; } = -1;
        /// <summary>The least clearance (cells) a node needs to be used.</summary>
        public int MinClearance { get; private set; } = 1;

        private readonly float[] _distance;
        private readonly int[] _settledStamp, _seenStamp;
        private int _stamp;
        private readonly Heap _open;

        public SurfaceFlowField(SurfaceGrid grid)
        {
            Grid = grid;
            int n = grid.Data.NodeCount;
            _distance = new float[n];
            _settledStamp = new int[n];
            _seenStamp = new int[n];
            _open = new Heap(Mathf.Max(64, n / 8));
        }

        /// <summary>
        /// Distances to Target, from it outwards. Stops once StopAt is settled (or fills everything with -1).
        /// Returns whether StopAt can reach the target (always true when filling everything).
        /// </summary>
        public bool Compute(int target, int stopAt, int minClearance = 1)
        {
            SurfaceGridData data = Grid.Data;
            Target = target;
            MinClearance = Mathf.Max(1, minClearance);
            _stamp++;
            _open.Clear();
            if (target < 0) return false;

            Seen(target, 0f);
            float cell = data.CellSize;
            while (_open.Count > 0)
            {
                _open.Pop(out float d, out int node);
                if (_settledStamp[node] == _stamp || d > _distance[node]) continue;   // already done, or a stale entry
                _settledStamp[node] = _stamp;
                if (node == stopAt) return true;

                // Backwards: who can get HERE. Crawls go both ways, so that's this node's own neighbours...
                for (int bit = 0; bit < SurfaceGridData.Around.Length; bit++)
                {
                    int from = data.StepTo(node, bit);
                    if (from >= 0) Relax(from, d + SurfaceGridData.StepLength[bit] * cell);
                }
                // ...and whatever drops onto it.
                foreach (int from in data.DropsInto(node))
                    Relax(from, d + (data.CellOf(from).y - data.CellOf(node).y) * cell * DropCost);
            }
            return stopAt < 0;
        }

        /// <summary>How far (m) a node is from the target, or +infinity if it isn't known to reach it.</summary>
        public float DistanceAt(int node) =>
            _stamp > 0 && node >= 0 && _settledStamp[node] == _stamp ? _distance[node] : float.PositiveInfinity;

        /// <summary>The neighbour (crawl or drop) to go to next from this node, or -1 if none is nearer the target.</summary>
        public int Next(int node)
        {
            SurfaceGridData data = Grid.Data;
            float best = DistanceAt(node);
            int next = -1;
            for (int bit = 0; bit < SurfaceGridData.Around.Length; bit++)
            {
                int to = data.StepTo(node, bit);
                if (to < 0) continue;
                float d = DistanceAt(to);
                if (d < best) { best = d; next = to; }
            }
            data.DropsFrom(node, out int start, out int end);
            for (int i = start; i < end; i++)
            {
                int to = data.DropTo[i];
                float d = DistanceAt(to);
                if (d < best) { best = d; next = to; }
            }
            return next;
        }

        private void Relax(int node, float d)
        {
            if (_settledStamp[node] == _stamp) return;
            if (Grid.Data.Clearance[node] < MinClearance) return;
            if (_seenStamp[node] == _stamp && d >= _distance[node]) return;
            Seen(node, d);
        }

        private void Seen(int node, float d)
        {
            _seenStamp[node] = _stamp;
            _distance[node] = d;
            _open.Push(d, node);
        }

        /// <summary>A plain binary min-heap of (distance, node). Stale entries are skipped when popped.</summary>
        private sealed class Heap
        {
            private float[] _keys;
            private int[] _values;
            public int Count { get; private set; }

            public Heap(int capacity)
            {
                _keys = new float[capacity];
                _values = new int[capacity];
            }

            public void Clear() => Count = 0;

            public void Push(float key, int value)
            {
                if (Count == _keys.Length)
                {
                    System.Array.Resize(ref _keys, Count * 2);
                    System.Array.Resize(ref _values, Count * 2);
                }
                int i = Count++;
                while (i > 0)
                {
                    int parent = (i - 1) / 2;
                    if (_keys[parent] <= key) break;
                    _keys[i] = _keys[parent];
                    _values[i] = _values[parent];
                    i = parent;
                }
                _keys[i] = key;
                _values[i] = value;
            }

            public void Pop(out float key, out int value)
            {
                key = _keys[0];
                value = _values[0];
                float lastKey = _keys[--Count];
                int lastValue = _values[Count];
                int i = 0;
                while (true)
                {
                    int child = i * 2 + 1;
                    if (child >= Count) break;
                    if (child + 1 < Count && _keys[child + 1] < _keys[child]) child++;
                    if (_keys[child] >= lastKey) break;
                    _keys[i] = _keys[child];
                    _values[i] = _values[child];
                    i = child;
                }
                _keys[i] = lastKey;
                _values[i] = lastValue;
            }
        }
    }
}
