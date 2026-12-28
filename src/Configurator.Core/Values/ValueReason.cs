namespace Configurator.Core.Values
{
    /// <summary>Why a value is refused, undetermined, or shown only as the raw value.</summary>
    public enum ValueReason
    {
        None,

        /// <summary>A number for a text item, a text for a number, or a raw value of another kind.</summary>
        WrongKind,

        /// <summary>A text that is no number, or has more than one decimal separator.</summary>
        MalformedNumber,

        /// <summary>Not-a-number, infinity, or too large to be shown as a decimal number.</summary>
        NotANumber,
        NotAnOption,
        TextTooLong,
        OutsideDataType,

        /// <summary>The device cannot hold exactly this number.</summary>
        BetweenDeviceValues,
        BetweenSteps,
        BelowMinimum,
        AboveMaximum,

        /// <summary>The minimum is above the maximum after references are resolved.</summary>
        LimitsContradict,

        /// <summary>The item that holds a limit has not been read, or holds a special value.</summary>
        LimitUnknown,

        /// <summary>The item that holds the scale or the decimals has not been read, or holds a special value.</summary>
        ScaleUnknown,

        /// <summary>The scale or the decimals taken from another item cannot be used.</summary>
        ScaleUnusable
    }
}
