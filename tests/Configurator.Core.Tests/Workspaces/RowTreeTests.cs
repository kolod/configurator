using System.Collections.Generic;
using System.Linq;
using Configurator.Core.Communication;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.Core.Tests.Workspaces
{
    public class RowTreeTests
    {
        private static RowTree Create(Dictionary<ItemKey, RawValue> values = null)
        {
            var tree = new RowTree(WorkspaceFixtures.Panel);
            Show(tree, values ?? WorkspaceFixtures.PanelValues());
            return tree;
        }

        private static void Show(RowTree tree, Dictionary<ItemKey, RawValue> values) => tree.SetValues(new ValueLookup(values), values.Keys);

        /// <summary>One word for each row: the level as dots, then the number or the name of the heading.</summary>
        private static string Text(RowTree tree) => string.Join(" ", tree.Rows.Select(r => new string('.', r.Level) +
            (r.Number.Length > 0 ? r.Number : r.Name?.ToString() ?? (r.Kind == RowKind.Group ? "Other" : "Unknown"))));

        private static Row Find(RowTree tree, string name) => tree.Rows.Single(r => r.ToString() == name);

        [Fact]
        public void GroupsAreOpenAndParametersWithSubparametersAreClosed()
        {
            var tree = Create();
            // Groups in the order of "groups", without the empty one; parameters in file order; then "Other".
            Assert.Equal("Motor .M1 .M2 Basic .B1 .B2 .B3 .B4 Other .CODE .LIM .IO .RST .T", Text(tree));
            Assert.Equal(new[] { true, true, true, false }, new[] { "Motor", "M1", "M2", "B1" }.Select(n => Find(tree, n).HasChildren));
            Assert.Equal(new[] { RowKind.Group, RowKind.Parameter }, tree.Rows.Take(2).Select(r => r.Kind));
            Assert.Null(Find(tree, "M1").Key);
            Assert.Equal("B1", Find(tree, "B1").Key.ToString());
        }

        [Fact]
        public void WithoutGroupsParametersAreOnTheFirstLevel()
        {
            var tree = new RowTree(DescriptionFixtures.Device("relay.yaml"));
            Assert.Equal("1 2 1-20 010 SN T-low ALM", Text(tree));
        }

        [Fact]
        public void UnknownItemsComeLast()
        {
            var tree = Create(WorkspaceFixtures.PanelValues(("Z9", WorkspaceFixtures.Number(1)), ("M1", WorkspaceFixtures.Number(1))));
            Assert.EndsWith(".T Unknown .M1 .Z9", Text(tree));
            Assert.Equal(new[] { RowKind.Unknown, RowKind.Unknown, RowKind.Unknown }, tree.Rows.Reverse().Take(3).Select(r => r.Kind));
            Assert.Null(tree.Rows.Last().Item);
            tree.SetValues(ValueLookup.Empty, new ItemKey[0]);
            Assert.EndsWith(" .T", Text(tree));
        }

        [Fact]
        public void OpensAndClosesOneRow()
        {
            var tree = Create();
            var changes = 0;
            tree.Changed += (sender, e) => changes++;
            var row = Find(tree, "M1");
            tree.Toggle(row);
            Assert.StartsWith("Motor .M1 ..M1[1] ..M1[2] ..M1[3] .M2 Basic", Text(tree));
            Assert.Equal(RowKind.Subparameter, tree.Rows[2].Kind);
            Assert.Same(row, tree.Rows[2].Parent);
            tree.Toggle(Find(tree, "Motor"));
            Assert.StartsWith("Motor Basic", Text(tree));
            tree.Toggle(Find(tree, "Motor"));
            Assert.StartsWith("Motor .M1 ..M1[1]", Text(tree));
            tree.Toggle(row);
            Assert.StartsWith("Motor .M1 .M2", Text(tree));
            Assert.Equal(4, changes);
            tree.Toggle(Find(tree, "B1"));
            Assert.Equal(4, changes);
        }

        [Fact]
        public void OpensAndClosesAllRows()
        {
            var tree = Create();
            tree.OpenAll();
            Assert.StartsWith("Motor .M1 ..M1[1] ..M1[2] ..M1[3] .M2 ..M2[1] ..M2[2] Basic", Text(tree));
            tree.CloseAll();
            Assert.Equal("Motor Basic Other", Text(tree));
        }

        [Theory]
        [InlineData("m1[2", "Motor .M1 ..M1[2]")]
        [InlineData(" MAXIMUM ", "Basic .B2")]
        [InlineData("shaft", "Basic .B2")]
        [InlineData("speed", "Basic .B2 .B3")]
        [InlineData("nothing like this", "")]
        public void SearchKeepsFoundRowsAndTheirParents(string text, string expected)
        {
            var tree = Create();
            var before = Text(tree);
            tree.CloseAll();
            tree.OpenAll();
            tree.Toggle(Find(tree, "M1"));
            tree.Toggle(Find(tree, "M2"));
            Assert.Equal(before, Text(tree));
            tree.Search(text);
            Assert.Equal(expected, Text(tree));
            tree.Search("");
            Assert.Equal(before, Text(tree));
        }

        [Fact]
        public void WhatIsBelowAFoundRowCanBeOpened()
        {
            var tree = Create();
            tree.Search("motor");
            // The group and a parameter are found; everything below the group belongs to it.
            Assert.Equal("Motor .M1 .M2", Text(tree));
            tree.Toggle(Find(tree, "M1"));
            Assert.Equal("Motor .M1 ..M1[1] ..M1[2] ..M1[3] .M2", Text(tree));
            tree.Search("basic");
            Assert.Equal("Basic", Text(tree));
            tree.Toggle(tree.Rows[0]);
            Assert.Equal("Basic .B1 .B2 .B3 .B4", Text(tree));
            // The search does not change what was open before it.
            tree.Search(null);
            Assert.StartsWith("Motor .M1 .M2 Basic .B1", Text(tree));
        }

        [Fact]
        public void SearchesInTheLanguageOfTheWindow()
        {
            var tree = Create();
            tree.Search("найбільша");
            Assert.Equal("", Text(tree));
            tree.Language = "uk";
            Assert.Equal("Basic .B2", Text(tree));
            Assert.Equal("найбільша", tree.SearchText);
        }

        [Fact]
        public void HidesRowsWhoseConditionIsFalse()
        {
            var tree = Create(WorkspaceFixtures.PanelValues(("B1", WorkspaceFixtures.Number(0))));
            // M2 is hidden because all its subparameters are.
            Assert.Equal("Motor .M1 Basic .B1 .B3 .B4 Other .CODE .LIM .IO .RST .T", Text(tree));
            tree.Search("Maximum");
            Assert.Empty(tree.Rows);
            tree.ShowHidden = true;
            Assert.Equal("Basic .B2", Text(tree));
            tree.Search("");
            Assert.StartsWith("Motor .M1 .M2 Basic .B1 .B2", Text(tree));
            Assert.Equal("M2 B2", string.Join(" ", tree.Rows.Where(r => r.IsHidden)));
            tree.ShowHidden = false;
            Show(tree, WorkspaceFixtures.PanelValues());
            Assert.StartsWith("Motor .M1 .M2 Basic .B1 .B2", Text(tree));
        }

        [Fact]
        public void AnUnknownConditionDoesNotHide() =>
            Assert.StartsWith("Motor .M1 .M2 Basic .B1 .B2", Text(Create(WorkspaceFixtures.PanelValues(("B1", null)))));

        [Fact]
        public void AGroupIsHiddenWithAllItsParameters()
        {
            var yaml = WorkspaceFixtures.Yaml.Replace("name: Rated current,", "name: Rated current, visibleIf: expert,");
            var tree = new RowTree(DescriptionFixtures.ReadText(yaml).Value);
            Show(tree, WorkspaceFixtures.PanelValues(("B1", WorkspaceFixtures.Number(0))));
            Assert.StartsWith("Basic .B1", Text(tree));
        }

        [Fact]
        public void KeepsTheRowsWhenOtherValuesAreShown()
        {
            var tree = Create();
            tree.Toggle(Find(tree, "M1"));
            var rows = tree.Rows;
            Show(tree, WorkspaceFixtures.PanelValues(("M1[1]", WorkspaceFixtures.Number(99))));
            Assert.Equal(rows, tree.Rows);
        }

        [Fact]
        public void KnowsWhatTheVisibilityNeeds()
        {
            string Needed(string key) => string.Join(" ", ItemDependencies.OfVisibility(WorkspaceFixtures.Panel, WorkspaceFixtures.Panel.Find(key)));
            Assert.Equal("B1", Needed("B2"));
            Assert.Equal("", Needed("B1"));
        }
    }
}
