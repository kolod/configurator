using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.App.Tests;
using Configurator.Core.Interfaces;
using Configurator.Core.Resources;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Communication;
using Configurator.Core.Tests.Routing;
using Xunit;
using static Configurator.App.Tests.LayoutCheck;

namespace Configurator.Router.Tests
{
    /// <summary>No text is cut off in any language, at normal and at double size (FR-027).</summary>
    [Collection(nameof(AppText))]
    public class LayoutTests : TemporaryFolder
    {
        public static IEnumerable<object[]> Cases => TextTables.Languages.SelectMany(l => new[] { 1, 2 }.Select(s => new object[] { l, s }));

        private static T Place<T>(T form) where T : Form
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-10000, -10000);
            form.ShowInTaskbar = false;
            return form;
        }

        /// <summary>From the first start to a failure with a main program; meanwhile nothing moves.</summary>
        [WindowTheory]
        [MemberData(nameof(Cases))]
        public void NoTextIsCutOff(string language, int scale) => WindowThread.Run(async () =>
        {
            var lines = new SimulatedLines();
            var line = lines.Add(new AdapterInfo("COM12", null, null, null, "USB Serial Port (COM12)"));
            lines.AddDrive(line, DriveFixtures.Settings);
            var addresses = new[] { "192.168.100.100" };
            try
            {
                UiFont.Scale = scale;
                AppText.SetLanguage(language);
                using (var router = new LocalRouter(lines))
                using (var form = Place(new RouterForm(RouterSettings.Load(Path.Combine(Folder, "x.ini")), () => lines.Adapters, () => addresses, router.Create)))
                {
                    form.Show();
                    var size = form.Size;
                    CheckAll();
                    form.CallChoice.Checked = true;
                    CheckAll();
                    form.HostField.Text = "192.168.100.100";
                    CheckAll();
                    router.RealPort = TestRouter.GetFreePort();
                    form.StartButton.PerformClick();
                    CheckAll();
                    await Wait(() => form.HintText.Length > 0);
                    CheckAll();
                    await Stop();

                    form.WaitChoice.Checked = true;
                    form.PortField.Text = "";
                    CheckAll();
                    form.PortField.Text = "47502";
                    var key = form.KeyField.Text;
                    form.KeyField.Text = "";
                    CheckAll();
                    form.KeyField.Text = key;
                    form.StartButton.PerformClick();
                    await Wait(() => form.StartButton.Enabled);
                    CheckAll();
                    var before = form.HintText;
                    await TestRouter.Run(() => router.ConnectWrongly());
                    await Wait(() => form.HintText != before);
                    CheckAll();
                    RouterKey.TryParse(key, out var parsed);
                    await TestRouter.Run(() => router.Connect(parsed));
                    router.OpenLine(0, DriveFixtures.Settings);
                    await Wait(() => form.LineText.StartsWith("COM12"));
                    CheckAll();
                    LocalRouter.PullOut(line);
                    router.OpenLine(0, new ModbusRtuConnection(9600, new SerialFrame('E', 1), 1));
                    router.Disconnect();
                    router.Connect(parsed);
                    router.OpenLine(0, DriveFixtures.Settings);
                    await Wait(() => form.HintText.StartsWith("COM12"));
                    CheckAll();

                    void CheckAll()
                    {
                        Check(form);
                        Assert.Equal(size, form.Size);
                    }

                    async Task Stop()
                    {
                        form.StartButton.PerformClick();
                        await Wait(() => form.PortField.Enabled);
                    }
                }

                foreach (var dialog in new[] { new QuestionForm("Stop_Question", "Button_Stop", "192.168.100.100"), new QuestionForm("NewKey_Question", "Button_NewKey") })
                {
                    using (Place(dialog))
                    {
                        dialog.Show();
                        Check(dialog);
                    }
                }

                using (var error = Place(new ErrorDialog("x")))
                {
                    error.Show();
                    Check(error);
                }
            }
            finally
            {
                UiFont.Scale = 1;
                AppText.SetLanguage("en");
            }
        });

        [Fact]
        public void EveryWindowIsTested() => Assert.Equal(new[] { nameof(ErrorDialog), nameof(QuestionForm), nameof(RouterForm) },
            typeof(RouterForm).Assembly.GetTypes().Where(t => typeof(Form).IsAssignableFrom(t) && !t.IsAbstract).Select(t => t.Name).OrderBy(n => n));

        private static async Task Wait(Func<bool> condition)
        {
            for (var i = 0; i < 2000 && !condition(); i++)
                await Task.Delay(10);
            Assert.True(condition());
        }
    }
}
