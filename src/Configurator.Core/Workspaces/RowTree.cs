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

        public bool HasChildren => Children.Count > 0;
        public bool IsOpen { get; internal set; }

        /// <summary>The visibility condition is false; such a row is in the list only on request.</summary>
        public bool IsHidden { get; internal set; }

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
        public void SetValues(IValueLookup values, IEnumerable<ItemKey> keys)
        {
            var unknown = keys.Where(k => _description.Find(k) == null).OrderBy(k => k.ToString(), StringComparer.Ordinal).ToList();
            var isChanged = !unknown.SequenceEqual(_unknown.Children.Select(r => r.Key));
            if (isChanged)
            {
                _unknown.Children.Clear();
                _unknown.Children.AddRange(unknown.Select(k => new Row(RowKind.Unknown, _unknown, key: k)));
            }

            foreach (var root in _roots)
                SetHidden(root, values, ref isChanged);
            if (isChanged)
                Update();
        }

        private IEnumerable<Row> AllRows => _roots.SelectMany(r => r.SelfAndDescendants);

        private bool SetHidden(Row row, IValueLookup values, ref bool isChanged)
        {
            var hidden = 0;
            foreach (var child in row.Children)
                hidden += SetHidden(child, values, ref isChanged) ? 1 : 0;
            var isHidden = row.HasChildren
                ? hidden == row.Children.Count
                : row.Item?.VisibleIf != null && _evaluator.Evaluate(row.Item.VisibleIf, values, row.Item).State == ConditionState.False;
            isChanged |= isHidden != row.IsHidden;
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
        /// <returns>Whether the row is shown.</returns>
        private bool Collect(Row row, bool isWanted, List<Row> rows)
        {
            if (row.IsHidden && !_showHidden)
                return false;
            isWanted = isWanted || Matches(row);
            var start = rows.Count;
            rows.Add(row);
            var hasRowsBelow = false;
            foreach (var child in row.Children)
                hasRowsBelow |= Collect(child, isWanted, rows);
            var isShown = row.HasChildren ? hasRowsBelow : isWanted;
            var keep = !isShown ? 0 : row.IsOpen ? rows.Count - start : 1;
            rows.RemoveRange(start + keep, rows.Count - start - keep);
            return isShown;
        }
    }
}
