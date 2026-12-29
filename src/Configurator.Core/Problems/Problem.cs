using System.Collections.Generic;

namespace Configurator.Core.Problems
{
    public enum Severity { Error, Warning }

    /// <summary>Codes of contracts/problems.md; the contract spelling is given by <see cref="ProblemText.KeyOf(ProblemCode)"/>.</summary>
    public enum ProblemCode
    {
        Syntax,
        ForbiddenYaml,
        LimitExceeded,
        FormatTooNew,
        MissingField,
        UnknownField,
        WrongType,
        OutOfRange,
        Duplicate,
        FieldConflict,
        UnknownReference,
        ReferenceCycle,
        InvalidLimits,
        InvalidDefault,
        LossyDisplay,
        NoUsableInterface,
        SameAddress,
        UnknownInterface,
        MissingEnglish,
        UnknownItem,
        ValueMismatch,
        CompletenessMismatch,
        NoVersions,
        NotAnArchive,
        DamagedEntry,
        UnexpectedEntry,
        MissingEntry,
        ForeignVersion,
        InvalidRoute
    }

    /// <summary>Words inside messages that must be translated, unlike names taken from the file.</summary>
    public enum Term
    {
        Anchor,
        Alias,
        Tag,
        Number,
        Integer,
        Text,
        Boolean,
        List,
        Mapping,
        Name,
        Reference,
        Condition,
        FileSize,
        Nesting,
        ItemCount,
        ReferenceChain,
        ConditionSize,
        SeveralDocuments,
        EmptyFile,
        InvalidUtf8,
        InvalidSyntax,
        TabIndentation,
        Parameter,

        /// <summary>The parameter exists, but its subparameters hold the values.</summary>
        ParameterWithSubparameters,
        Group,
        OptionList,
        SubparameterSet,
        Interface
    }

    /// <summary>One finding in a file. Arguments are strings from the file or <see cref="Term"/> values.</summary>
    public sealed class Problem
    {
        public Problem(Severity severity, ProblemCode code, string file, int? line, int? column, string subject,
            params object[] arguments)
        {
            Severity = severity;
            Code = code;
            File = file;
            Line = line;
            Column = column;
            Subject = subject;
            Arguments = arguments;
        }

        public Severity Severity { get; }
        public ProblemCode Code { get; }
        public string File { get; }
        public int? Line { get; }
        public int? Column { get; }

        /// <summary>The item or section the problem belongs to, or null.</summary>
        public string Subject { get; }

        public IReadOnlyList<object> Arguments { get; }

        public override string ToString() => ProblemText.Format(this, "en");
    }
}
