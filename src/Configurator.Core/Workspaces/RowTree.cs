using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;

namespace Configurator.Core.Workspaces
{
    public enum RowKind
    {
        /// <summary>A group of the description, or "Other" (without <see cref="Row.Group"/>) for parameters without one.</summary>
        Group,
        Parameter,
        Subparameter,

        /// <summary>An item that the description does not have, or the heading above them, which has no key.</summary>
        Unknown
    }

    /// <summary>Whether the parameter of a row can be written; see "Emphases of a row" in data-model.md.</summary>
    public enum RowAccess
    {
        /// <summary>Also for everything that is no parameter of the description.</summary>
        Usual,
        ReadOnly,

        /// <summary>Writing has a condition, whether it is fulfilled or not.</summary>
        Restricted
    }

    /// <summary>One line of the table. The object stays the same while the description does.</summary>
    public sealed class Row
    {
        internal Row(RowKind kind, Row parent, Group group = null, Parameter parameter = null, Item item = null, ItemKey key = null)
        {
            Kind = kind;
            Parent = parent;
            Level = parent == null ? 0 : parent.Level + 1;
            Group = group;
            Parameter = parameter;
            Item = item;
            Key = key ?? item?.Key;
        }

        public RowKind Kind { get; }
        public Row Parent { get; }
        public int Level { get; }
        public Group Group { get; }
        public Parameter Parameter { get; }

        /// <summary>Null for everything without a value, and for items that the description does not have.</summary>
        public Item Item { get; }

        /// <summary>Null for everything without a value.</summary>
        public ItemKey Key { get; }

        public RowAccess Access => Item == null ? RowAccess.Usual : Item.Access == Descriptions.Access.Read ? RowAccess.ReadOnly :
            Item.WriteIf != null ? RowAccess.Restricted : RowAccess.Usual;

        public bool HasChildren => Children.Count > 0;
        public bool IsOpen { get; internal set; }

        /// <summary>The visibility condition is false; such a row is in the list only on request.</summary>
        public bool IsHidden { get; internal set; }

        /// <summary>How many values differ in this row and below it; 0 without a second source.</summary>
        public int Differences { get; internal set; }

        /// <summary>How many values in this row and below it could not be compared, because one is not known.</summary>
        public int NotComparable { get; internal set; }

        /// <summary>As the manufacturer writes it; empty for a group.</summary>
        public string Number => Key?.ToString() ?? Parameter?.Number ?? "";

        /// <summary>Null for "Other", for unknown items and their heading.</summary>
        public LocalizedText Name => Item?.Name ?? Parameter?.Name ?? Group?.Name;

        public LocalizedText Description => Item?.Description ?? Parameter?.Description;

        internal List<Row> Children { get; } = new List<Row>();

        internal IEnumerable<Row> SelfAndDescendants => new[] { this }.Concat(Children.SelectMany(c => c.SelfAndDescendants));

        public override string ToString() => Number.Length > 0 ? Number : Name?.ToString() ?? Kind.ToString();
    }

    /// <summary>The rows of the table: opened and closed, found and hidden ones; see "Rows" in data-model.md.</summary>
    public sealed class RowTree
    {
        private readonly DeviceDescription _description;
        private readonly ConditionEvaluator _evaluator;
        private readonly List<Row> _roots = new List<Row>();
        private readonly Row _unknown = new Row(RowKind.Unknown, null) { IsOpen = true };
        private string _search = "";
        private string _language = "en";
        private bool _showHidden;
        private bool _onlyDifferences;
        private HashSet<Row> _openBeforeSearch;

        public RowTree(DeviceDescription description)
        {
            _description = description;
            _evaluator = new ConditionEvaluator(description);
            var groups = description.Groups.ToDictionary(g => g, g => new Row(RowKind.Group, null, g) { IsOpen = true });
            var other = groups.Count == 0 ? null : new Row(RowKind.Group, null) { IsOpen = true };
            foreach (var parameter in description.Parameters)
            {
                var parent = parameter.Group == null ? other : groups[parameter.Group];
                var row = new Row(RowKind.Parameter, parent, parameter: parameter, item: parameter.IsContainer ? null : parameter.Items[0]);
                if (parameter.IsContainer)
                    row.Children.AddRange(parameter.Items.Select(i => new Row(RowKind.Subparameter, row, parameter: parameter, item: i)));
                (parent?.Children ?? _roots).Add(row);
            }

            _roots.AddRange(description.Groups.Select(g => groups[g]).Concat(new[] { other }).Where(g => g?.HasChildren == true));
            _roots.Add(_unknown);
            Rebuild();
        }

        /// <summary>The list has changed, or which of its rows count as hidden.</summary>
        public event EventHandler Changed;

        /// <summary>What the table shows, from top to bottom.</summary>
        public IReadOnlyList<Row> Rows { get; private set; }

        /// <summary>The language in which names and descriptions are searched.</summary>
        public string Language
        {
            get => _language;
            set
            {
                if (_language == value)
                    return;
                _language = value;
                if (_search.Length > 0)
                    ApplySearch();
            }
        }

        /// <summary>Also rows whose visibility condition is false.</summary>
        public bool ShowHidden
        {
            get => _showHidden;
            set
            {
                if (_showHidden == value)
                    return;
                _showHidden = value;
                Update();
            }
        }

        /// <summary>Only rows whose two values differ, with their parents, which are opened (FR-028).</summary>
        public bool OnlyDifferences
        {
            get => _onlyDifferences;
            set
            {
                if (_onlyDifferences == value)
                    return;
                _onlyDifferences = value;
                foreach (var row in AllRows.Where(r => value && r.Differences > 0))
                    row.IsOpen = true;
                Update();
            }
        }

        public int Differences => _roots.Sum(r => r.Differences);

        public int NotComparable => _roots.Sum(r => r.NotComparable);

        /// <summary>
        /// The next or previous row that differs, also in closed rows, which are opened then. After the last one comes
        /// the first one. Rows that a search leaves out do not count. Null if there is none.
        /// </summary>
        /// <param name="from">Null for the beginning.</param>
        public Row FindDifference(Row from, bool forward)
        {
            var all = new List<Row>();
            foreach (var root in _roots)
                Collect(root, _search.Length == 0, all, true);
            var start = all.IndexOf(from);
            var found = Enumerable.Range(0, all.Count).Where(i => all[i].Key != null && all[i].Differences > 0).ToList();
            if (found.Count == 0)
                return null;
            var row = all[forward
                ? found.Where(i => i > start).DefaultIfEmpty(found[0]).First()
                : found.Where(i => i < start).DefaultIfEmpty(found[found.Count - 1]).Last()];
            var isChanged = false;
            for (var parent = row.Parent; parent != null; parent = parent.Parent)
            {
                isChanged |= !parent.IsOpen;
                parent.IsOpen = true;
            }

            if (isChanged)
                Update();
            return row;
        }

        /// <summary>Opens what is above the row of an item. Null if a search or a condition hides it.</summary>
        public Row Reveal(ItemKey key)
        {
            var row = AllRows.FirstOrDefault(r => r.Key != null && r.Key.Equals(key));
            var closed = new List<Row>();
            for (var parent = row?.Parent; parent != null; parent = parent.Parent)
            {
                if (!parent.IsOpen)
                    closed.Add(parent);
            }

            closed.ForEach(r => r.IsOpen = true);
            if (closed.Count > 0)
                Update();
            return Rows.Contains(row) ? row : null;
        }

        public string SearchText => _search;

        /// <summary>
        /// Keeps the rows whose number, name or description contains the text, what is below them, and their
        /// parents, which are opened. An empty text ends the search and restores what was open before.
        /// </summary>
        public void Search(string text)
        {
            text = (text ?? "").Trim();
            if (text == _search)
                return;
            if (_search.Length == 0)
                _openBeforeSearch = new HashSet<Row>(AllRows.Where(r => r.IsOpen));
            _search = text;
            if (text.Length > 0)
            {
                ApplySearch();
                return;
            }

            foreach (var row in AllRows)
                row.IsOpen = _openBeforeSearch.Contains(row);
            Update();
        }

        public void Toggle(Row row)
        {
            if (!row.HasChildren)
                return;
            row.IsOpen = !row.IsOpen;
            Update();
        }

        public void OpenAll() => SetAll(true);

        public void CloseAll() => SetAll(false);

        /// <summary>
        /// Other values: they decide what is hidden and which unknown items there are. The list stays the same
        /// unless one of both changes.
        /// </summary>
        /// <param name="keys">All items about which something is known.</param>
        /// <param name="compare">The result of a row with a value; null without a second source.</param>
        public void SetValues(IValueLookup values, IEnumerable<ItemKey> keys, Func<Row, RowResult> compare = null)
        {
            var unknown = keys.Where(k => _description.Find(k) == null).OrderBy(k => k.ToString(), StringComparer.Ordinal).ToList();
            var isChanged = !unknown.SequenceEqual(_unknown.Children.Select(r => r.Key));
            if (isChanged)
            {
                _unknown.Children.Clear();
                _unknown.Children.AddRange(unknown.Select(k => new Row(RowKind.Unknown, _unknown, key: k)));
            }

            foreach (var root in _roots)
                SetHidden(root, values, compare, ref isChanged);
            if (isChanged)
                Update();
        }

        private IEnumerable<Row> AllRows => _roots.SelectMany(r => r.SelfAndDescendants);

        private bool SetHidden(Row row, IValueLookup values, Func<Row, RowResult> compare, ref bool isChanged)
        {
            var hidden = 0;
            var result = compare == null || row.Key == null ? RowResult.None : compare(row);
            var differences = Comparison.IsDifference(result) ? 1 : 0;
            var notComparable = result == RowResult.NotComparable ? 1 : 0;
            foreach (var child in row.Children)
            {
                hidden += SetHidden(child, values, compare, ref isChanged) ? 1 : 0;
                differences += child.Differences;
                notComparable += child.NotComparable;
            }

            var isHidden = row.HasChildren
                ? hidden == row.Children.Count
                // A difference must not disappear silently.
                : differences == 0 && row.Item?.VisibleIf != null && _evaluator.Evaluate(row.Item.VisibleIf, values, row.Item).State == ConditionState.False;
            isChanged |= isHidden != row.IsHidden;
            if (_onlyDifferences && differences > 0 != row.Differences > 0)
            {
                isChanged = true;
                row.IsOpen |= differences > 0;
            }

            row.Differences = differences;
            row.NotComparable = notComparable;
            return row.IsHidden = isHidden;
        }

        private void SetAll(bool open)
        {
            foreach (var row in AllRows)
                row.IsOpen = open;
            Update();
        }

        private void ApplySearch()
        {
            foreach (var root in _roots)
                OpenToMatches(root);
            Update();

            bool OpenToMatches(Row row)
            {
                var below = false;
                foreach (var child in row.Children)
                    below |= OpenToMatches(child);
                row.IsOpen = below;
                return below || MatchesByItself(row);
            }
        }

        private bool Matches(Row row) =>
            Contains(row.Number) || Contains(row.Name?.Get(_language)) || Contains(row.Description?.Get(_language));

        /// <summary>A subparameter has inherited texts, which are no reason to open the parameter that was found by them.</summary>
        private bool MatchesByItself(Row row)
        {
            var parent = row.Kind == RowKind.Subparameter ? row.Parent : null;
            return Contains(row.Number) && !Contains(parent?.Number) || IsOwn(row.Name, parent?.Name) || IsOwn(row.Description, parent?.Description);

            bool IsOwn(LocalizedText text, LocalizedText inherited) =>
                Contains(text?.Get(_language)) && text.Get(_language) != inherited?.Get(_language);
        }

        private bool Contains(string text) => text?.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0;

        private void Update()
        {
            Rebuild();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void Rebuild()
        {
            var rows = new List<Row>();
            foreach (var root in _roots.Where(r => r != _unknown || r.HasChildren))
                Collect(root, _search.Length == 0, rows);
            Rows = rows;
        }

        /// <param name="isWanted">No search, or something above the row was found.</param>
        /// <param name="isAll">Also what is below closed rows.</param>
        /// <returns>Whether the row is shown.</returns>
        private bool Collect(Row row, bool isWanted, List<Row> rows, bool isAll = false)
        {
            if (row.IsHidden && !_showHidden)
                return false;
            isWanted = isWanted || Matches(row);
            var start = rows.Count;
            rows.Add(row);
            var hasRowsBelow = false;
            foreach (var child in row.Children)
                hasRowsBelow |= Collect(child, isWanted, rows, isAll);
            var isShown = row.HasChildren ? hasRowsBelow : isWanted && (!_onlyDifferences || row.Differences > 0);
            var keep = !isShown ? 0 : row.IsOpen || isAll ? rows.Count - start : 1;
            rows.RemoveRange(start + keep, rows.Count - start - keep);
            return isShown;
        }
    }
}
