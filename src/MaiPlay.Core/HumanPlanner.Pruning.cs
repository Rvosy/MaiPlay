namespace MaiPlay.Core;

public static partial class HumanPlanner
{
    // 每轮独占工作区。候选按缺口数、成本和生成次序排列，保留同分时的稳定顺序。
    private sealed class BeamPruning(int width, PreparedSearch search)
    {
        private readonly record struct Layout(int? Left, int? LeftDirection, int? LeftBranch, bool? LeftFull,
            int? Right, int? RightDirection, int? RightBranch, bool? RightFull);
        private readonly record struct Ranked(State State, double Cost, int Order);
        private readonly List<Ranked> _ranked = [];
        private readonly List<Ranked> _selected = [];
        private readonly List<Ranked> _earliest = [];
        private readonly HashSet<(ActionKey, ActionKey, bool)> _seen = [];
        private readonly Dictionary<Layout, (Ranked Left, Ranked Right)> _layouts = [];
        private readonly HashSet<State> _included = new(ReferenceEqualityComparer.Instance);

        private static int Compare(Ranked a, Ranked b)
        {
            var skipped = a.State.Skipped.CompareTo(b.State.Skipped);
            if (skipped != 0) return skipped;
            var cost = a.Cost.CompareTo(b.Cost);
            return cost != 0 ? cost : a.Order.CompareTo(b.Order);
        }

        public List<State> Select(List<State> states)
        {
            if (states.Count <= 1) return states;
            _ranked.Clear();
            _selected.Clear();
            _earliest.Clear();
            _seen.Clear();
            _layouts.Clear();
            _included.Clear();
            var minimum = int.MaxValue;
            foreach (var s in states) minimum = Math.Min(minimum, s.Skipped);
            // 有足够多的不同布局与时机时，带额外缺口的候选无需计算前瞻。
            Rank(states, minimum, true);
            foreach (var row in _ranked)
            {
                var s = row.State;
                if (!_seen.Add((new(s.Left), new(s.Right), s.Crossed))) continue;
                var l = s.Left;
                var r = s.Right;
                var layout = new Layout(l?.DemandId, l?.Direction, l?.Branch, l?.FullSlide,
                    r?.DemandId, r?.Direction, r?.Branch, r?.FullSlide);
                if (!_layouts.TryGetValue(layout, out var pair))
                {
                    _layouts.Add(layout, (row, row));
                    Select(row);
                    if (_selected.Count == width) break;
                }
                else if (l?.End < pair.Left.State.Left?.End || r?.End < pair.Right.State.Right?.End)
                    _layouts[layout] = (l?.End < pair.Left.State.Left?.End ? row : pair.Left,
                        r?.End < pair.Right.State.Right?.End ? row : pair.Right);
            }
            if (_selected.Count < width)
            {
                // 同一布局还要保留两只手分别最早释放的状态，避免把长按后唯一可行的衔接剪掉。
                foreach (var (left, right) in _layouts.Values)
                {
                    _earliest.Add(left with { Order = _earliest.Count });
                    _earliest.Add(right with { Order = _earliest.Count });
                }
                _earliest.Sort(Compare);
                foreach (var row in _earliest)
                {
                    Select(row);
                    if (_selected.Count == width) break;
                }
            }
            if (_selected.Count < width)
            {
                _seen.Clear();
                Fill();
                if (_selected.Count < width && _ranked.Count < states.Count)
                {
                    _ranked.Clear();
                    Rank(states, minimum, false);
                    Fill();
                }
            }
            _selected.Sort(Compare);
            var result = new List<State>(_selected.Count);
            foreach (var row in _selected) result.Add(row.State);
            return result;
        }

        private void Select(Ranked row)
        {
            if (_included.Add(row.State)) _selected.Add(row with { Order = _selected.Count });
        }

        private void Fill()
        {
            foreach (var row in _ranked)
            {
                var s = row.State;
                if (!_seen.Add((new(s.Left), new(s.Right), s.Crossed))) continue;
                Select(row);
                if (_selected.Count == width) break;
            }
        }

        private void Rank(List<State> states, int minimum, bool first)
        {
            foreach (var s in states)
                if ((s.Skipped == minimum) == first)
                    _ranked.Add(new(s, s.Cost + TailLookahead(s, search, search.Model), _ranked.Count));
            _ranked.Sort(Compare);
        }
    }
}
