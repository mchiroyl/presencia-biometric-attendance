using System.Text.RegularExpressions;

namespace SchoolAttendance.Domain.Policies;

public static partial class TemplateFormatValidator
{
    private const string LibFprintPrefix = "LIBFPRINT-v1:";

    // Un FpPrint de libfprint no es un FMD ANSI: se etiqueta para evitar mezclar motores.
    public static string? Validate(string value, string mode)
    {
        if (mode == "simulation")
        {
            return SimulatedRegex().IsMatch(value) ? "SIMULATION-v1" : null;
        }

        if (value.StartsWith(LibFprintPrefix, StringComparison.Ordinal))
        {
            var data = value[LibFprintPrefix.Length..];
            if (!Base64Regex().IsMatch(data))
            {
                return null;
            }

            try
            {
                var bytes = Convert.FromBase64String(data);
                return bytes.Length is >= 32 and <= 40000 && Convert.ToBase64String(bytes) == data
                    ? "LIBFPRINT-v1"
                    : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        return value.Contains('<') && !XmlEntityRegex().IsMatch(value) ? "ANSI-FMD-XML" : null;
    }

    [GeneratedRegex(@"^SIMULATED-FMD:[a-zA-Z0-9_-]{1,100}$")]
    private static partial Regex SimulatedRegex();

    [GeneratedRegex(@"^[A-Za-z0-9+/]+={0,2}$")]
    private static partial Regex Base64Regex();

    [GeneratedRegex(@"<!DOCTYPE|<!ENTITY", RegexOptions.IgnoreCase)]
    private static partial Regex XmlEntityRegex();
}
