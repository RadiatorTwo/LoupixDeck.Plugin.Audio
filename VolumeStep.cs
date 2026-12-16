using System.Globalization;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Audio;

/// <summary>
/// How far one dial detent or button press moves a volume. A step set on the command wins, then the
/// plugin-wide setting, then the step built into the command (2 % for devices, 5 % for applications).
/// </summary>
internal static class VolumeStep
{
    /// <summary>The plugin-wide step in percent. 0, the default, leaves every command at its built-in step.</summary>
    public const string SettingKey = "volume.step";

    /// <summary>Built-in step of everything that changes a device's volume.</summary>
    public const int DeviceDefault = 2;

    /// <summary>Built-in step of everything that changes an application's volume.</summary>
    public const int AppDefault = 5;

    private const int MaxPercent = 100;

    /// <summary>
    /// The step as a 0..1 scalar. Read on every use, so a changed setting reaches an open folder too.
    /// </summary>
    /// <param name="settings">The plugin settings.</param>
    /// <param name="commandStep">The step set on the command in percent, or null.</param>
    /// <param name="builtIn">The step used when neither the command nor the setting names one.</param>
    public static float Scalar(IPluginSettings settings, int? commandStep, int builtIn)
    {
        long global = settings.Get(SettingKey, 0L);
        long percent = commandStep ?? (global > 0 ? global : builtIn);
        return Math.Min(percent, MaxPercent) / 100f;
    }

    private const string FieldName = "step";

    /// <summary>The form parameter that holds the step. Empty for a new assignment, which follows the setting.</summary>
    public static CommandParameter Parameter { get; } =
        new(CommandOptions.ParameterName, typeof(string)) { IsForm = true };

    /// <summary>
    /// The step a command carries, or null when it follows the setting.
    /// <para>
    /// Before the form existed the parameter was a plain number, pre-filled with the built-in step. Such
    /// a number is still read, but one equal to <paramref name="legacyDefault"/> counts as not chosen:
    /// nearly every saved binding carries it without the user having picked it, and would otherwise
    /// never follow the setting. While the setting is unset the result is the same either way.
    /// </para>
    /// </summary>
    /// <param name="value">The parameter's stored value.</param>
    /// <param name="legacyDefault">The value older versions pre-filled, or null when the command had no step.</param>
    public static int? Read(string? value, int? legacyDefault)
    {
        if (CommandOptions.TryReadInt(ParameterFormValues.Parse(value), FieldName, out int step))
            return step == 0 ? null : Math.Abs(step);

        if (!CommandOptions.TryParseInt(value, out int legacy) || legacy == 0) return null;

        legacy = Math.Abs(legacy);
        return legacy == legacyDefault ? null : legacy;
    }

    /// <summary>The step of a command whose form follows its target (parameter index 1), as a 0..1 scalar.</summary>
    public static float Of(CommandContext ctx, int builtIn) =>
        Scalar(ctx.Host.Settings, Read(ctx.Parameters is { Length: > 1 } p ? p[1] : null, builtIn), builtIn);

    /// <summary>The form with the step field.</summary>
    /// <param name="request">The host's request.</param>
    /// <param name="legacyDefault">See <see cref="Read"/>.</param>
    public static Task<ParameterForm?> Form(ParameterFormRequest request, int? legacyDefault)
    {
        // Carries the number of an older binding over into the form. Once the form holds the field,
        // empty included, the user's entry stands.
        int? carriedOver = request.Values.ContainsKey(FieldName)
            ? null
            : Read(request.Parameters.LastOrDefault(), legacyDefault);

        return Task.FromResult<ParameterForm?>(new ParameterForm
        {
            Fields =
            [
                new FormField
                {
                    Name = FieldName,
                    Label = CommandOptions.Tr("Step size (%)"),
                    Description = CommandOptions.Tr("Volume change per step. Empty: the step size from the plugin settings."),
                    Kind = FormFieldKind.Integer,
                    Minimum = 1,
                    Maximum = MaxPercent,
                    Value = carriedOver?.ToString(CultureInfo.InvariantCulture)
                }
            ]
        });
    }
}

/// <summary>The fixed level of the set-volume commands, as a form parameter.</summary>
internal static class VolumeLevel
{
    private const string FieldName = "percent";
    private const int DefaultPercent = 50;

    /// <summary>The form parameter that holds the level. The plain number it is pre-filled with is the
    /// form every binding had before, which <see cref="Scalar"/> still reads.</summary>
    public static CommandParameter Parameter { get; } = new(CommandOptions.ParameterName, typeof(string))
    {
        IsForm = true,
        DefaultValue = DefaultPercent.ToString(CultureInfo.InvariantCulture)
    };

    /// <summary>The level to set (parameter index 1) as a 0..1 scalar.</summary>
    public static float Scalar(CommandContext ctx) =>
        Read(ctx.Parameters is { Length: > 1 } p ? p[1] : null) / 100f;

    private static int Read(string? value)
    {
        if (!CommandOptions.TryReadInt(ParameterFormValues.Parse(value), FieldName, out int percent) &&
            !CommandOptions.TryParseInt(value, out percent))
        {
            percent = DefaultPercent;
        }

        return Math.Clamp(percent, 0, 100);
    }

    /// <summary>The form with the level slider.</summary>
    public static Task<ParameterForm?> Form(ParameterFormRequest request) =>
        Task.FromResult<ParameterForm?>(new ParameterForm
        {
            Fields =
            [
                new FormField
                {
                    Name = FieldName,
                    Label = CommandOptions.Tr("Volume (%)"),
                    Kind = FormFieldKind.Slider,
                    Minimum = 0,
                    Maximum = 100,
                    Step = 1,
                    Value = request.Values.ContainsKey(FieldName)
                        ? null
                        : Read(request.Parameters.LastOrDefault()).ToString(CultureInfo.InvariantCulture)
                }
            ]
        });
}

/// <summary>Shared pieces of the form parameters.</summary>
internal static class CommandOptions
{
    /// <summary>Name of the form parameter. Always the last one of a command.</summary>
    public const string ParameterName = "options";

    /// <summary>The host shows form texts as given, so they are translated here.</summary>
    public static string Tr(string english) => AudioButtonLayouts.Translate(english);

    public static bool TryReadInt(IReadOnlyDictionary<string, string> values, string field, out int result)
    {
        result = 0;
        return values.TryGetValue(field, out string? text) && TryParseInt(text, out result);
    }

    /// <summary>Reads a whole number; a slider may store one with decimals.</summary>
    public static bool TryParseInt(string? text, out int result)
    {
        result = 0;
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number) ||
            Math.Abs(number) > 1_000_000m)
        {
            return false;
        }

        result = (int)Math.Round(number);
        return true;
    }
}
