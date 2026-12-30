using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using Configurator.App.Localization;
using Configurator.Core.Interfaces;
using Configurator.Core.Workspaces;

namespace Configurator.App.Controls
{
    /// <summary>
    /// The devices found, as pictures under the headings of their kinds (research R-21). A label has only the port and the
    /// address, because Windows cuts longer ones.
    /// </summary>
    internal sealed class DeviceList : ListView
    {
        private static readonly DeviceKind[] Kinds = { DeviceKind.Previous, DeviceKind.Identified, DeviceKind.NotIdentified, DeviceKind.OtherType };

        private readonly List<FoundDevice> _devices = new List<FoundDevice>();

        public DeviceList()
        {
            View = View.LargeIcon;
            MultiSelect = false;
            HideSelection = false;
            ShowGroups = true;
            Groups.AddRange(Kinds.Select(k => new ListViewGroup()).ToArray());
        }

        /// <summary>The device that the user chose, or null.</summary>
        public FoundDevice Chosen => SelectedIndices.Count == 0 ? null : _devices[SelectedIndices[0]];

        /// <summary>Shows these devices; what was chosen stays chosen.</summary>
        public void ShowDevices(IReadOnlyList<FoundDevice> devices)
        {
            if (!_devices.SequenceEqual(devices.Take(_devices.Count)))
            {
                _devices.Clear();
                Items.Clear();
            }

            foreach (var device in devices.Skip(_devices.Count).ToList())
            {
                _devices.Add(device);
                var kind = Array.IndexOf(Kinds, device.Kind);
                var settings = (ModbusRtuConnection)device.Attempt.Settings;
                Items.Add(new ListViewItem(SourceNames.GetPort(device.Attempt.Adapter) + SourceNames.Separator + settings.Address, kind, Groups[kind]));
            }
        }

        /// <param name="iconSize">In pixels.</param>
        public void ApplyTexts(int iconSize)
        {
            AccessibleName = AppText.Get("Connection_Devices");
            for (var i = 0; i < Kinds.Length; i++)
                Groups[i].Header = AppText.Get(Kinds[i]);
            if (LargeImageList?.ImageSize.Width == iconSize)
                return;
            var old = LargeImageList;
            var images = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(iconSize, iconSize) };
            foreach (var kind in Kinds)
                images.Images.Add(Draw(kind, iconSize));
            LargeImageList = images;
            old?.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                LargeImageList?.Dispose();
            base.Dispose(disposing);
        }

        /// <summary>Drawn for every size, so that it is sharp with enlarged text too.</summary>
        internal static Bitmap Draw(DeviceKind kind, int size)
        {
            var bitmap = new Bitmap(size, size);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                // Everything below is drawn on a field of 48 by 48.
                graphics.ScaleTransform(size / 48f, size / 48f);
                DrawDevice(graphics);
                switch (kind)
                {
                    case DeviceKind.Previous:
                        DrawHeart(graphics);
                        break;
                    case DeviceKind.NotIdentified:
                        DrawQuestion(graphics);
                        break;
                    case DeviceKind.OtherType:
                        DrawCrossedCircle(graphics);
                        break;
                }
            }

            return bitmap;
        }

        /// <summary>A box with a display, keys and terminals.</summary>
        private static void DrawDevice(Graphics graphics)
        {
            using (var body = new SolidBrush(Color.FromArgb(0xE4, 0xE8, 0xED)))
            using (var dark = new SolidBrush(Color.FromArgb(0x4A, 0x55, 0x63)))
            using (var display = new SolidBrush(Color.FromArgb(0x1F, 0x6F, 0x8B)))
            using (var line = new Pen(Color.FromArgb(0x4A, 0x55, 0x63), 2))
            {
                graphics.FillRectangle(body, 9, 4, 28, 38);
                graphics.DrawRectangle(line, 9, 4, 28, 38);
                graphics.FillRectangle(display, 14, 9, 18, 9);
                for (var i = 0; i < 3; i++)
                    graphics.FillEllipse(dark, 14 + 7 * i, 22, 4, 4);
                for (var i = 0; i < 4; i++)
                    graphics.FillRectangle(dark, 13 + 5.5f * i, 35, 3.5f, 5);
            }
        }

        private static void DrawHeart(Graphics graphics)
        {
            using (var path = new GraphicsPath())
            using (var red = new SolidBrush(Color.FromArgb(0xD6, 0x1F, 0x2C)))
            using (var edge = new Pen(Color.White, 2))
            {
                path.AddBezier(36, 46, 20, 35, 24, 23, 31, 24);
                path.AddBezier(31, 24, 34, 24.5f, 36, 27, 36, 29);
                path.AddBezier(36, 29, 36, 27, 38, 24.5f, 41, 24);
                path.AddBezier(41, 24, 48, 23, 52, 35, 36, 46);
                path.CloseFigure();
                graphics.DrawPath(edge, path);
                graphics.FillPath(red, path);
            }
        }

        private static void DrawQuestion(Graphics graphics)
        {
            using (var back = new SolidBrush(Color.FromArgb(0xFF, 0xC8, 0x2E)))
            using (var edge = new Pen(Color.FromArgb(0x4A, 0x55, 0x63), 1.5f))
            using (var sign = new Pen(Color.Black, 2.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                graphics.FillEllipse(back, 25, 25, 21, 21);
                graphics.DrawEllipse(edge, 25, 25, 21, 21);
                graphics.DrawBezier(sign, 32, 32.5f, 32, 27.5f, 40, 28, 39, 33);
                graphics.DrawBezier(sign, 39, 33, 38.5f, 35, 35.5f, 35, 35.5f, 38);
                graphics.FillEllipse(Brushes.Black, 33.9f, 40, 3.2f, 3.2f);
            }
        }

        private static void DrawCrossedCircle(Graphics graphics)
        {
            using (var sign = new Pen(Color.FromArgb(0xB4, 0x1E, 0x1E), 4))
            {
                graphics.FillEllipse(Brushes.White, 26, 26, 19, 19);
                graphics.DrawEllipse(sign, 27, 27, 17, 17);
                graphics.DrawLine(sign, 30, 41, 41, 30);
            }
        }
    }
}
