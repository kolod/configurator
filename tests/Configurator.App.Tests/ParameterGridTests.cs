using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Configurator.App.Controls;
using Configurator.App.Localization;
using Configurator.Core.Archives;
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

        private static readonly DeviceDescription LargeWithDefaults =
            DescriptionFixtures.ReadText(WorkspaceFixtures.LargeYaml(2000).Replace("max: 600,", "max: 600, default: 5,")).Value;

        /// <summary>SC-001; the median tells what the code needs, because other programs can only make it slower.</summary>
        [WindowFact]
        public void TwoThousandParametersHaveNoVisibleDelay() => WithGrid(LargeWithDefaults, (grid, tree) =>
        {
            // Every row is compared with its default value and with the file.
            grid.SetSource(tree, new RowValues(LargeWithDefaults) { Source = new Source(name => 70), FileSource = new Source(name => 71) });
            Assert.Contains(tree.Rows, r => r.Item != null);
            Assert.True(grid.DisplayedRowCount(false) > 10);
            var watch = new Stopwatch();
            var times = new List<double>();
            for (var i = 0; i < 100; i++)
            {
                watch.Restart();
                grid.FirstDisplayedScrollingRowIndex = i * 37 % 1900;
                Draw(grid).Dispose();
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
                Draw(grid).Dispose();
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

        /// <summary>Values by the number of the parameter.</summary>
        private sealed class Source : IRowSource
        {
            private readonly Func<string, long?> _find;

            public Source(Func<string, long?> find) => _find = find;

            public RawValue Find(ItemKey key) => _find(key.ToString()) is long value ? RawValue.FromInteger(value) : null;
            public UnreadReason? FindUnread(ItemKey key) => null;
            public bool IsUnread(ItemKey key) => false;
            public bool IsWaiting(ItemKey key) => false;
            public bool IsOld(ItemKey key) => false;
            public bool IsEdited(ItemKey key) => false;
        }

        /// <summary>
        /// The names tell the access, whether the second value is another one than the first ("d"), and whether the first one
        /// is not the default value ("n").
        /// </summary>
        private static readonly string[] Combinations = { "U-", "U-d", "U-n", "U-dn", "W-", "W-d", "W-n", "W-dn", "R-", "R-d" };

        private static DeviceDescription CreateCombinations()
        {
            var yaml = WorkspaceFixtures.Yaml;
            var parameters = Combinations.Select((c, i) => $"  - {{ id: \"{c}\", name: Name, description: Text, address: {{ modbus: {{ area: holding, register: {200 + i} }} }}, type: uint16, " +
                $"default: 5, access: {(c[0] == 'R' ? "read" : "read-write")}{(c[0] == 'W' ? ", writeIf: expert" : "")} }}\n");
            var result = DescriptionFixtures.ReadText(yaml.TrimEnd() + "\n" + string.Concat(parameters));
            Assert.True(result.Problems.Count == 0, DescriptionFixtures.Describe(result));
            return result.Value;
        }

        private static long? First(string name) => !name.Contains("-") ? (long?)null : name.Contains("n") ? 6 : 5;
        private static long? Second(string name) => name.Contains("d") ? 7 : First(name);

        private static void WithCombinations(Action<ParameterGrid, RowTree, RowValues> action)
        {
            var description = CreateCombinations();
            WithGrid(description, (grid, tree) =>
            {
                var values = new RowValues(description) { Source = new Source(First), SecondSource = new Source(Second), Mode = ComparisonMode.Everything };
                grid.SetHeaders("One", "Two");
                grid.SetSource(tree, values);
                grid.GetColors = () => RowColors.Get(false, Color.White, Color.Black);
                Application.DoEvents();
                action(grid, tree, values);
            });
        }

        /// <summary>Windows draws nothing outside the screen, where the test windows are.</summary>
        private static Bitmap Draw(ParameterGrid grid)
        {
            var picture = new Bitmap(grid.Width, grid.Height);
            grid.DrawToBitmap(picture, grid.ClientRectangle);
            return picture;
        }

        /// <summary>As the grid draws the cell.</summary>
        private static DataGridViewCellStyle StyleOf(ParameterGrid grid, int row, int column)
        {
            DataGridViewCellStyle style = null;
            DataGridViewCellFormattingEventHandler keep = (sender, e) => style = e.RowIndex == row && e.ColumnIndex == column ? e.CellStyle.Clone() : style;
            grid.CellFormatting += keep;
            Assert.NotNull(grid[column, row].FormattedValue);
            grid.CellFormatting -= keep;
            return style;
        }

        /// <summary>The formula of WCAG 2.</summary>
        private static double Contrast(Color first, Color second)
        {
            var (a, b) = (Luminance(first), Luminance(second));
            return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

            double Luminance(Color color) => 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
            double Linear(byte part) => part / 255.0 <= 0.03928 ? part / 255.0 / 12.92 : Math.Pow((part / 255.0 + 0.055) / 1.055, 2.4);
        }

        [WindowFact]
        public void EveryCombinationIsReadableAndHasPlacesOfItsOwn() => WithCombinations((grid, tree, values) =>
        {
            Assert.Equal(21, Contrast(Color.White, Color.Black), 3);
            Assert.Equal(4.499, Contrast(Color.White, Color.FromArgb(0x00, 0x78, 0xD7)), 3);
            foreach (var name in Combinations)
            {
                var index = IndexOf(tree, name);
                var styles = Enumerable.Range(0, grid.ColumnCount).Select(c => StyleOf(grid, index, c)).ToList();
                Assert.All(styles, s => Assert.True(Contrast(s.BackColor, s.ForeColor) >= 4.5 && Contrast(s.SelectionBackColor, s.SelectionForeColor) >= 4.5, name));

                // The background belongs to the whole row, and stays recognisable if the row is chosen.
                var isDifferent = name.Contains("d");
                Assert.Equal(isDifferent ? Rgb(0xFF, 0xE8, 0xB0) : Rgb(255, 255, 255), styles.Select(s => s.BackColor.ToArgb()).Distinct().Single());
                Assert.Equal(isDifferent ? Rgb(0x7A, 0x52, 0x00) : Rgb(0x0A, 0x5C, 0xAD), styles.Select(s => s.SelectionBackColor.ToArgb()).Distinct().Single());
                Assert.Equal(Rgb(255, 255, 255), styles.Select(s => s.SelectionForeColor.ToArgb()).Distinct().Single());

                var access = name[0] == 'R' ? Rgb(0x5F, 0x5F, 0x5F) : name[0] == 'W' ? Rgb(0x8A, 0x2A, 0x7A) : Rgb(0, 0, 0);
                Assert.Equal(new[] { access, access }, styles.Take(2).Select(s => s.ForeColor.ToArgb()));
                // Each value for itself; the second one of "d" is never the default value, except for a diagnostic parameter.
                AssertValue(styles[2], name.Contains("n"));
                AssertValue(styles[ParameterGrid.SecondColumn], name[0] != 'R' && name.Length > 2);
                Assert.Equal(new[] { Rgb(0, 0, 0), Rgb(0, 0, 0) }, new[] { styles[3], styles[4] }.Select(s => s.ForeColor.ToArgb()));
                Assert.All(new[] { 0, 1, 3, 4 }, c => Assert.False(styles[c].Font.Bold));
            }

            void AssertValue(DataGridViewCellStyle style, bool isNotDefault) =>
                Assert.Equal((isNotDefault, isNotDefault ? Rgb(0x0B, 0x4F, 0xA8) : Rgb(0, 0, 0)), (style.Font.Bold, style.ForeColor.ToArgb()));
        });

        private static int Rgb(int red, int green, int blue) => Color.FromArgb(red, green, blue).ToArgb();

        [WindowFact]
        public void TheEditorIsReadableToo() => WithCombinations((grid, tree, values) =>
        {
            foreach (var choices in new[] { new (string, RawValue)[0], new[] { ("Five", RawValue.FromInteger(5)) } })
            {
                grid.GetOffer = row => WorkspaceFixtures.CreateOffer("6", choices);
                foreach (var name in Combinations.Where(c => c[0] != 'R'))
                {
                    grid.CurrentCell = grid[0, IndexOf(tree, name)];
                    Assert.True(grid.StartEdit());
                    var editor = grid.EditingControl;
                    Assert.True(Contrast(editor.BackColor, editor.ForeColor) >= 4.5, name);
                    Assert.Equal(name.Contains("n"), editor.Font.Bold);
                    Assert.Equal(name.Contains("d") ? Rgb(0xFF, 0xE8, 0xB0) : Rgb(255, 255, 255), editor.BackColor.ToArgb());
                    grid.CancelEntry();
                }
            }
        });

        /// <summary>What is really on the screen, also for the headings that the grid draws over all columns.</summary>
        [WindowFact]
        public void TheColoursAreDrawn() => WithCombinations((grid, tree, values) =>
        {
            grid.CurrentCell = grid[0, IndexOf(tree, "U-d")];
            grid.FirstDisplayedScrollingRowIndex = IndexOf(tree, "U-") - 1;
            Check("U-", 0xFFFFFF);
            Check("W-d", 0xFFE8B0);
            Check("U-d", 0x7A5200);
            grid.CurrentCell = grid[0, IndexOf(tree, "U-")];
            Check("U-", 0x0A5CAD);

            void Check(string name, int expected)
            {
                using (var picture = Draw(grid))
                {
                    var bounds = grid.GetRowDisplayRectangle(IndexOf(tree, name), true);
                    Assert.True(bounds.Height > 0);
                    foreach (var column in Enumerable.Range(0, grid.ColumnCount))
                    {
                        // At the right end of the cell, where no text is.
                        var cell = grid.GetCellDisplayRectangle(column, IndexOf(tree, name), true);
                        Assert.Equal(expected, picture.GetPixel(cell.Right - 5, cell.Top + 3).ToArgb() & 0xFFFFFF);
                    }
                }
            }
        });

        [WindowTheory]
        [InlineData(true, "White", "Black")] // high contrast, also with white windows
        [InlineData(false, "Black", "White")]
        [InlineData(false, "Ivory", "Black")]
        [InlineData(false, "White", "Navy")]
        public void OtherThemesKeepTheirColours(bool isHighContrast, string window, string text) => WithCombinations((grid, tree, values) =>
        {
            var index = IndexOf(tree, "W-dn");
            Assert.Equal(Rgb(0xFF, 0xE8, 0xB0), StyleOf(grid, index, 2).BackColor.ToArgb());

            // It takes effect with the next drawing, which every change of the theme brings.
            grid.GetColors = () => RowColors.Get(isHighContrast, Color.FromName(window), Color.FromName(text));
            Draw(grid).Dispose();
            foreach (var column in Enumerable.Range(0, grid.ColumnCount))
            {
                var style = StyleOf(grid, index, column);
                Assert.Equal((SystemColors.Window, SystemColors.WindowText, SystemColors.Highlight, SystemColors.HighlightText),
                    (style.BackColor, style.ForeColor, style.SelectionBackColor, style.SelectionForeColor));
                Assert.Equal(column == 2 || column == ParameterGrid.SecondColumn, style.Font.Bold);
            }

            Assert.StartsWith("≠", Cell(grid, index, ParameterGrid.SecondColumn));
            Assert.Contains("Not the default value.", RowText.GetDetails(tree.Rows[index], values));
            grid.GetColors = () => RowColors.Get(false, Color.White, Color.Black);
            Draw(grid).Dispose();
            Assert.Equal(Rgb(0xFF, 0xE8, 0xB0), StyleOf(grid, index, 2).BackColor.ToArgb());
        });

        [WindowFact]
        public void TheDetailsNameEveryEmphasis() => WithCombinations((grid, tree, values) =>
        {
            foreach (var name in Combinations)
            {
                var row = tree.Rows.Single(r => r.ToString() == name);
                values.SecondSource = new Source(Second);
                values.FileSource = null;
                var details = RowText.GetDetails(row, values);
                Assert.Equal(name.Contains("d"), details.Contains("The values differ."));
                Assert.Equal((name.Contains("n") ? 1 : 0) + (name[0] != 'R' && name.Length > 2 ? 1 : 0), Count(details, "Not the default value."));
                Assert.Equal(name[0] == 'R', details.Contains("Read-only."));
                Assert.Equal(name[0] == 'W', details.Contains("Writing is restricted by a condition.") && details.Contains("Only for experts"));
                Assert.Equal(name[0] == 'W', details.Contains("Writing is restricted by a condition."));

                // With one value the details tell the one of the file.
                values.SecondSource = null;
                values.FileSource = new Source(Second);
                details = RowText.GetDetails(row, values);
                Assert.Equal(name[0] != 'R' && name.Contains("d"), details.Contains("Differs from the file. Value in the file: 7"));
                Assert.Equal(name.Contains("n") ? 1 : 0, Count(details, "Not the default value."));
                Assert.Equal(details.Contains("Differs from the file"), values.Get(row).IsDifferent);
                Assert.Equal(First(name).ToString(), RowText.GetValue(row, values.Get(row)));
            }

            int Count(string text, string part) => text.Split(new[] { part }, StringSplitOptions.None).Length - 1;
        });
    }
}
