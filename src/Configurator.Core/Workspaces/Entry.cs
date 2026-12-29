using System.Collections.Generic;
using Configurator.Core.Descriptions;
using Configurator.Core.Values;

namespace Configurator.Core.Workspaces
{
    /// <summary>Why no value can be entered in a row.</summary>
    public enum EditObstacle
    {
        None,

        /// <summary>A heading, or a parameter that only holds subparameters.</summary>
        NoValue,

        /// <summary>The description does not have the parameter.</summary>
        UnknownItem,
        ReadOnly,

        /// <summary>A measured value, although the description allows writing it.</summary>
        Diagnostic,
        WaitForOperation,

        /// <summary>It would not be clear which of the two sources is meant.</summary>
        Comparison,

        /// <summary>The connection was lost: connect again, or disconnect to change the file.</summary>
        Lost,

        /// <summary>Function 06 cannot write the parameter.</summary>
        NotWritable,
        OpenFile,

        /// <summary>Values loaded from the device have to be saved before they can be changed.</summary>
        SaveFirst,

        /// <summary>Such a parameter has no value in a file.</summary>
        NotInFile
    }

    /// <summary>What an editor starts with.</summary>
    public sealed class EntryOffer
    {
        internal EntryOffer(string text, bool isSecret, IReadOnlyList<EntryChoice> choices, int chosen, bool isTextPossible)
        {
            Text = text;
            IsSecret = isSecret;
            Choices = choices;
            Chosen = chosen;
            IsTextPossible = isTextPossible;
        }

        /// <summary>The present value without its unit; empty for a secret, and when it is not known or has no meaning.</summary>
        public string Text { get; }

        /// <summary>The entry has to be masked.</summary>
        public bool IsSecret { get; }

        /// <summary>Options and special values; empty for a secret, whose choice could be read over the shoulder.</summary>
        public IReadOnlyList<EntryChoice> Choices { get; }

        /// <summary>The place of the present value in the list, or -1.</summary>
        public int Chosen { get; }

        /// <summary>False if only the list can be used.</summary>
        public bool IsTextPossible { get; }
    }

    public sealed class EntryChoice
    {
        internal EntryChoice(string text, RawValue value)
        {
            Text = text;
            Value = value;
        }

        /// <summary>Different for every value of a list.</summary>
        public string Text { get; }

        public RawValue Value { get; }
    }

    /// <summary>What became of an entry.</summary>
    public sealed class EntryResult
    {
        internal EntryResult(RawValue toWrite = null, string reason = null, IReadOnlyList<string> nearest = null)
        {
            ToWrite = toWrite;
            Reason = reason;
            Nearest = nearest ?? new string[0];
        }

        public bool IsAccepted => Reason == null;

        /// <summary>Why the entry was refused; null otherwise.</summary>
        public string Reason { get; }

        /// <summary>The nearest valid values, as far as there are any.</summary>
        public IReadOnlyList<string> Nearest { get; }

        /// <summary>Online the value for <see cref="Workspace.PlanChange"/>; null offline, where the entry is kept already.</summary>
        public RawValue ToWrite { get; }
    }

    /// <summary>A parameter that was changed singly in the device.</summary>
    public sealed class ChangedValue
    {
        internal ChangedValue(Item item, string text)
        {
            Item = item;
            Text = text;
        }

        public Item Item { get; }

        /// <summary>What the device holds now, as far as it is known; masked for a secret.</summary>
        public string Text { get; }
    }
}
