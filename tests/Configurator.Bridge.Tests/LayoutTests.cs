using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;
using Configurator.App.Forms;
using Configurator.App.Localization;
using Configurator.App.Tests;
using Configurator.Core.Bridging;
using Configurator.Core.Resources;
using Configurator.Core.Routing;
using Configurator.Core.Tests.Archives;
using Configurator.Core.Tests.Bridging;
using Configurator.Core.Tests.Routing;
using Configurator.Router;
using Xunit;
using static Configurator.App.Tests.LayoutCheck;

namespace Configurator.Bridge.Tests
{
    /// <summary>No text is cut off in any language, at normal and at double size (FR-035).</summary>
    [Collection(nameof(AppText))]
    public class LayoutTests : TemporaryFolder
    {
        private const string LongAddress = "192.168.100.100";
        private const string Request = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"x\"}";

        public static IEnumerable<object[]> Languages => TextTables.Languages.Select(l => new object[] { l });
        public static IEnumerable<object[]> Cases => TextTables.Languages.SelectMany(l => new[] { 1, 2 }.Select(s => new object[] { l, s }));

        private static T Place<T>(T form) where T : Form
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-10000, -10000);
            form.ShowInTaskbar = false;
            return form;
        }

        private static async Task Wait(Func<bool> condition)
        {
            for (var i = 0; i < 2000 && !condition(); i++)
                await Task.Delay(10);
            Assert.True(condition());
        }

        /// <summary>From the first start to refused callers and a lost MCP server; meanwhile nothing moves.</summary>
        [WindowTheory]
        [MemberData(nameof(Cases))]
        public void NoTextIsCutOff(string language, int scale) => WindowThread.Run(async () =>
        {
            var (port, agentPort) = (TestRouter.GetFreePort(), TestRouter.GetFreePort());
            var (path, addresses) = (Path.Combine(Folder, "x.ini"), new List<string> { LongAddress });
            try
            {
                UiFont.Scale = scale;
                AppText.SetLanguage(language);
                using (var form = Place(new BridgeForm(BridgeSettings.Load(path), () => addresses, () => new[] { IPAddress.Loopback, IPAddress.Parse(LongAddress) }, LocalBridge.CreateHost)))
                {
                    form.ShowQuestion = dialog =>
                    {
                        CheckDialog(dialog);
                        return DialogResult.OK;
                    };
                    form.SetClipboard = text => false;
                    form.Show();
                    var size = form.Size;
                    CheckAll();
                    form.AgentPortField.Text = form.PortField.Text;
                    CheckAll();
                    form.PortField.Text = "";
                    CheckAll();
                    (form.PortField.Text, form.AgentPortField.Text) = (port.ToString(), agentPort.ToString());
                    form.AgentAddressList.SelectedIndex = 1;
                    CheckAll();
                    form.AgentAddressList.SelectedIndex = 0;
                    form.NewTokenButton.PerformClick();
                    form.NewKeyButton.PerformClick();
                    form.CopyKeyButton.PerformClick();
                    CheckAll();
                    form.ShowAgentSettings = dialog =>
                    {
                        CheckDialog(dialog);
                        dialog.CopyServerButton.PerformClick();
                        Check(dialog);
                        dialog.ShowButton.PerformClick();
                        Check(dialog);
                        dialog.GeneralChoice.Checked = true;
                        Check(dialog);
                        dialog.ChoosePath = name => Path.Combine(Folder, "part");
                        dialog.SaveValuesButton.PerformClick();
                        Check(dialog);
                    };
                    form.AgentSettingsButton.PerformClick();
                    CheckAll();

                    form.StartButton.PerformClick();
                    CheckAll();
                    await Wait(() => form.StartButton.Enabled);
                    CheckAll();
                    for (var i = 0; i < 2; i++)
                    {
                        var before = form.HintText;
                        await Assert.ThrowsAsync<RefusedException>(() => LocalBridge.Run(() => new SimulatedServer(port, RouterKey.Create())));
                        await Wait(() => form.HintText != before);
                        CheckAll();
                    }

                    RouterKey.TryParse(form.KeyField.Text, out var key);
                    var waiting = form.StateText;
                    var settings = BridgeSettings.Load(path);
                    using (await LocalBridge.Run(() => new SimulatedServer(port, key, name: "Hall 3, east side, second cabinet")))
                    {
                        await Wait(() => form.StateText != waiting);
                        CheckAll();
                        var without = form.AgentStateText;
                        using (var agent = await LocalBridge.Run(() =>
                            new SimulatedAgent(new Uri($"https://127.0.0.1:{agentPort}/mcp"), settings.Token.Text, SimulatedAgent.FromPem(File.ReadAllText(settings.CertificatePath)))))
                            await LocalBridge.Run(() => agent.Ask("POST", Request));
                        await Wait(() => form.AgentStateText != without);
                        CheckAll();
                    }

                    await Wait(() => form.StateText == waiting);
                    CheckAll();
                    form.StartButton.PerformClick();
                    CheckAll();
                    await Wait(() => form.PortField.Enabled);
                    CheckAll();

                    void CheckAll()
                    {
                        Check(form);
                        Assert.Equal(size, form.Size);
                    }
                }

                foreach (var dialog in new[]
                {
                    new QuestionForm("NewKey_Question", "Button_NewKey", "Hall 3 (" + LongAddress + ")"), new QuestionForm("NewToken_Question", "Button_NewToken"),
                    new QuestionForm("Close_Question", "Button_Close"), new QuestionForm("AgentAddress_Question", "Button_UseAddress", LongAddress),
                    new QuestionForm("Save_Question", "Button_Replace", @"C:\Users\user\Documents\project\.mcp.json")
                })
                    using (dialog)
                        CheckDialog(dialog);
                using (var error = new ErrorDialog("x"))
                    CheckDialog(error);
            }
            finally
            {
                UiFont.Scale = 1;
                AppText.SetLanguage("en");
            }

            void CheckDialog(Form dialog)
            {
                Place(dialog).Show();
                Check(dialog);
            }
        });

        /// <summary>All that can be told about the forwarding, with everything else that can stand beside it.</summary>
        [WindowTheory]
        [MemberData(nameof(Cases))]
        public void NoTextAboutTheForwardingIsCutOff(string language, int scale) => WindowThread.Run(async () =>
        {
            var path = Path.Combine(Folder, "x.ini");
            try
            {
                UiFont.Scale = scale;
                AppText.SetLanguage(language);
                using (var router = new SimulatedInternetRouter { PublicAddress = "203.100.113.107" })
                {
                    await LocalBridge.Run(() => router.LeaveBehind(path));
                    router.IsSilent = true;
                    SimulatedInternetRouter present = router;
                    using (var form = Place(new BridgeForm(BridgeSettings.Load(path), () => new[] { LongAddress }, () => new[] { IPAddress.Loopback },
                        s => LocalBridge.CreateHost(s, TimeSpan.Zero, present))))
                    {
                        form.ShowQuestion = dialog =>
                        {
                            Place(dialog).Show();
                            Check(dialog);
                            return DialogResult.OK;
                        };
                        form.SetClipboard = text => false;
                        form.Show();
                        var size = form.Size;
                        var before = form.HintText;
                        await Next();
                        router.IsSilent = false;
                        (form.PortField.Text, form.AgentPortField.Text) = (TestRouter.GetFreePort().ToString(), TestRouter.GetFreePort().ToString());
                        form.ForwardChoice.Checked = true;
                        CheckAll();
                        await Try(() => form.PublicAddressField.Text.Length > 0);
                        router.PublicAddress = "100.100.100.100";
                        await Try(() => form.HintText.Contains(router.PublicAddress));
                        router.PublicAddress = "";
                        await Try(() => router.Calls.Last().StartsWith("GetExternal"));
                        present = null;
                        await Try(() => true);
                        present = router;
                        foreach (var code in new[] { 501, 606, 718 })
                        {
                            router.Refuse = (action, port) => action == "AddPortMapping" ? code : 0;
                            await Try(() => router.Calls.Last().StartsWith("AddPort"));
                        }

                        async Task Try(Func<bool> condition)
                        {
                            form.StartButton.PerformClick();
                            await Wait(() => form.StartButton.Enabled);
                            // The longest that can stand together.
                            form.NewKeyButton.PerformClick();
                            form.NewTokenButton.PerformClick();
                            CheckAll();
                            await Wait(condition);
                            await Wait(() => form.HintText != AppText.Get("Forward_Searching"));
                            await Task.Delay(100);
                            CheckAll();
                            form.CopyKeyButton.PerformClick();
                            CheckAll();
                            await Wait(() => form.StartButton.Enabled);
                            form.StartButton.PerformClick();
                            await Wait(() => form.PortField.Enabled);
                            CheckAll();
                        }

                        async Task Next()
                        {
                            await Wait(() => form.HintText != before);
                            CheckAll();
                        }

                        void CheckAll()
                        {
                            Check(form);
                            Assert.Equal(size, form.Size);
                        }
                    }
                }
            }
            finally
            {
                UiFont.Scale = 1;
                AppText.SetLanguage("en");
            }
        });

        /// <summary>At normal size everything fits on a small screen.</summary>
        [WindowTheory]
        [MemberData(nameof(Languages))]
        public void FitsOnASmallScreen(string language) => WindowThread.Run(() =>
        {
            try
            {
                AppText.SetLanguage(language);
                var settings = BridgeSettings.Load(Path.Combine(Folder, "x.ini"));
                using (var form = Place(new BridgeForm(settings, () => new[] { LongAddress }, () => new[] { IPAddress.Loopback }, LocalBridge.CreateHost)))
                using (var dialog = Place(new AgentSettingsForm(settings)))
                {
                    form.Show();
                    dialog.Show();
                    // 1024 × 768 without the taskbar.
                    Assert.All(new Form[] { form, dialog }, f => Assert.True(f.Width <= 1024 && f.Height <= 728, f.GetType().Name + " " + f.Size));
                }
            }
            finally
            {
                AppText.SetLanguage("en");
            }
        });

        [Fact]
        public void EveryWindowIsTested() => Assert.Equal(new[] { nameof(AgentSettingsForm), nameof(BridgeForm), nameof(ErrorDialog), nameof(QuestionForm) },
            typeof(BridgeForm).Assembly.GetTypes().Where(t => typeof(Form).IsAssignableFrom(t) && !t.IsAbstract).Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal));
    }
}
