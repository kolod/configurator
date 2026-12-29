using System;
using System.Collections.Generic;
using System.Linq;
using Configurator.App.Localization;
using Configurator.Core.Workspaces;

namespace Configurator.App.Forms
{
    internal enum GoingOfflineReason
    {
        /// <summary>The user wants to leave a device that is connected.</summary>
        Leaving,

        /// <summary>The connection was lost just now.</summary>
        Lost,

        /// <summary>The user wants to leave a device whose connection was lost before.</summary>
        LeavingLost
    }

    /// <summary>
    /// Values were changed in the device, and the file does not have them (FR-038, FR-039). OK loads or saves them,
    /// but after a loss it first connects again; "No" goes on without them, but after a loss it saves what is known.
    /// </summary>
    internal sealed class GoingOfflineDialog : QuestionDialog
    {
        private readonly IReadOnlyList<ChangedValue> _changed;
        private readonly GoingOfflineReason _reason;

        public GoingOfflineDialog(IReadOnlyList<ChangedValue> changed, GoingOfflineReason reason)
        {
            _changed = changed;
            _reason = reason;
            ApplyLanguage();
        }

        protected override string Question => AppText.Get(_reason == GoingOfflineReason.Leaving ? "GoingOffline_Question" : "GoingOffline_Lost");

        protected override string Details => string.Join(Environment.NewLine, _changed.Select(c => AppText.Format("Detail_Line",
            c.Item.Key + " " + c.Item.Name.Get(AppText.Language), c.Text.Length == 0 ? "?" : c.Text)));

        protected override string AcceptText => AppText.Get(_reason == GoingOfflineReason.Leaving ? "GoingOffline_Load" :
            _reason == GoingOfflineReason.Lost ? "Bar_ConnectAgain" : "Incomplete_Save");

        protected override string OtherText => AppText.Get(_reason == GoingOfflineReason.Lost ? "Incomplete_Save" : "GoingOffline_Without");

        protected override string CancelText => AppText.Get(_reason == GoingOfflineReason.Leaving ? "GoingOffline_Stay" :
            _reason == GoingOfflineReason.Lost ? "Incomplete_DoNotSave" : "Button_Cancel");

        protected override void ApplyTexts()
        {
            base.ApplyTexts();
            Text = AppText.Get("GoingOffline_Title");
        }
    }
}
