using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Descriptions;
using Configurator.Core.Tests.Descriptions;
using Configurator.Core.Tests.Workspaces;
using Configurator.Core.Values;
using Configurator.Core.Workspaces;
using Xunit;

namespace Configurator.App.Tests
{
    [Collection(nameof(WindowTests))]
    public class ParameterGridTests
    {
        private static void WithGrid(DeviceDescription description, Action<ParameterGrid, RowTree> action) => WindowThread.Run(() =>
        {
            AppText.SetLanguage("en");
            using (var form = AppFixtures.Place(new Form { ClientSize = new Size(1000, 600), Font = UiFont.Get("en") }))
            using (var grid = new ParameterGrid { Dock = DockStyle.Fill })
            {
                form.Controls.Add(grid);
                form.Show();
                grid.ApplyLanguage();
                var tree = new RowTree(description);
                grid.SetSource(tree, new RowValues(description) { Culture = CultureInfo.InvariantCulture });
                Application.DoEvents();
                action(grid, tree);
            }
        });

        private static string Cell(ParameterGrid grid, int row, int column) => (string)grid[column, row].FormattedValue;

        private static int IndexOf(RowTree tree, string name) => tree.Rows.ToList().FindIndex(r => r.ToString() == name);

        [WindowFact]
        public void ShowsTheRowsOfTheTree() => WithGrid(WorkspaceFixtures.Panel, (grid, tree) =>
        {
            Assert.Equal(tree.Rows.Count, grid.RowCount);
            Assert.Equal(new[] { "Motor", "", "", "", "" }, Enumerable.Range(0, 5).Select(c => Cell(grid, 0, c)));
            var speed = IndexOf(tree, "B2");
            Assert.Equal(new[] { "B2", "Maximum speed", "–", "rpm", "Highest speed of the shaft" }, Enumerable.Range(0, 5).Select(c => Cell(grid, speed, c)));
            Assert.Equal("Other", Cell(grid, IndexOf(tree, "Group"), 0));
        });

        [WindowFact]
        public void OpensAndClosesByTheKeyboard() => WithGrid(WorkspaceFixtures.Panel, (grid, tree) =>
        {
            var row = IndexOf(tree, "M1");
            grid.CurrentCell = grid[0, row];
            Assert.True(grid.HandleKey(Keys.Right));
            Assert.Equal("M1[1]", Cell(grid, row + 1, 0));
            Assert.Equal("M1", grid.CurrentTreeRow.ToString());
            // An open row and one without rows below leave the key to the grid.
            Assert.False(grid.HandleKey(Keys.Right));
            grid.CurrentCell = grid[0, row + 2];
            Assert.False(grid.HandleKey(Keys.Right));
            Assert.True(grid.HandleKey(Keys.Left));
            Assert.Equal("M1", grid.CurrentTreeRow.ToString());
            Assert.True(grid.HandleKey(Keys.Left));
            Assert.Equal("M2", Cell(grid, row + 1, 0));
            Assert.True(grid.HandleKey(Keys.Left));
            Assert.Equal("Motor", grid.CurrentTreeRow.ToString());
            grid.CurrentCell = grid[2, 0];
            Assert.False(grid.HandleKey(Keys.Left));
        });

        [WindowFact]
        public void OpensAndClosesByTheMouse() => WithGrid(WorkspaceFixtures.Panel, (grid, tree) =>
        {
            var row = IndexOf(tree, "M1");
            void Click(int x)
            {
                var cell = grid.GetCellDisplayRectangle(0, row, false);
                var position = (IntPtr)((cell.Top + cell.Height / 2) << 16 | (cell.Left + x));
                NativeMethods.SendMessage(grid.Handle, NativeMethods.LeftButtonDown, (IntPtr)1, position);
                NativeMethods.SendMessage(grid.Handle, NativeMethods.LeftButtonUp, IntPtr.Zero, position);
            }

            var box = TreeCell.GetBox(tree.Rows[row], grid.Font, grid.RowTemplate.Height);
            Click(box.Left + box.Width / 2);
            Assert.True(tree.Rows[row].IsOpen);
            Click(TreeCell.GetTextLeft(tree.Rows[row], grid.Font, grid.RowTemplate.Height) + box.Width);
            Assert.True(tree.Rows[row].IsOpen);
            Assert.Equal("M1", grid.CurrentTreeRow.ToString());
            Click(box.Left + box.Width / 2);
            Assert.False(tree.Rows[row].IsOpen);
        });

        [WindowFact]
        public void KeepsTheChosenRowAndThePosition() => WithGrid(DescriptionFixtures.ReadText(WorkspaceFixtures.LargeYaml(2000)).Value, (grid, tree) =>
        {
            grid.FirstDisplayedScrollingRowIndex = 500;
            var top = tree.Rows[500];
            grid.CurrentCell = grid[1, 505];
            var current = grid.CurrentTreeRow;
            tree.OpenAll();
            Assert.Same(current, grid.CurrentTreeRow);
            Assert.Same(top, grid.GetRow(grid.FirstDisplayedScrollingRowIndex));
            Assert.Equal(1, grid.CurrentCell.ColumnIndex);
            tree.Search("P19.99");
            Assert.Equal(2, grid.RowCount);
            tree.Search("");
            tree.CloseAll();
            Assert.Equal(20, grid.RowCount);
            Assert.Equal(RowKind.Group, grid.CurrentTreeRow.Kind);
        });

        /// <summary>SC-001; the median tells what the code needs, because other programs can only make it slower.</summary>
        [WindowFact]
        public void TwoThousandParametersHaveNoVisibleDelay() => WithGrid(DescriptionFixtures.ReadText(WorkspaceFixtures.LargeYaml(2000)).Value, (grid, tree) =>
        {
            Assert.True(grid.DisplayedRowCount(false) > 10);
            var watch = new Stopwatch();
            var times = new List<double>();
            for (var i = 0; i < 100; i++)
            {
                watch.Restart();
                grid.FirstDisplayedScrollingRowIndex = i * 37 % 1900;
                grid.Update();
                times.Add(watch.Elapsed.TotalMilliseconds);
            }

            Assert.True(times.OrderBy(t => t).ElementAt(50) < 100, "scrolling: " + times.Max());

            Measure("open all", tree.OpenAll, 3620);
            Measure("close all", tree.CloseAll, 20);
            Measure("open all again", tree.OpenAll, 3620);
            Measure("search", () => tree.Search("P19"), 101);

            void Measure(string name, Action action, int rows)
            {
                watch.Restart();
                action();
                grid.Update();
                watch.Stop();
                Assert.Equal(rows, grid.RowCount);
                Assert.True(watch.ElapsedMilliseconds < 200, name + ": " + watch.ElapsedMilliseconds);
            }
        });

        [WindowFact]
        public void EveryStateHasASignOrATextOfItsOwn() => WithGrid(WorkspaceFixtures.Panel, (grid, tree) =>
        {
            var row = tree.Rows.Single(r => r.ToString() == "B1");
            var normal = new RowValue(RowState.Normal, "7");
            var others = Enum.GetValues(typeof(RowState)).Cast<RowState>().Except(new[] { RowState.Normal, RowState.NoValue, RowState.Waiting, RowState.Masked })
                .Select(s => new RowValue(s, "7")).Concat(new[] { new RowValue(RowState.Normal, "7", RowMarks.Edited), new RowValue(RowState.Old, "7", reason: "Reason") }).ToList();
            Assert.Equal("7", RowText.GetValue(row, normal));
            Assert.Equal("", RowText.Explain(row, normal));
            var texts = others.Select(v => RowText.GetValue(row, v)).ToList();
            Assert.DoesNotContain("7", texts);
            Assert.All(others, v => Assert.NotEmpty(RowText.Explain(row, v)));
            Assert.Contains("Reason", RowText.Explain(row, others.Last()));
        });
    }
}
