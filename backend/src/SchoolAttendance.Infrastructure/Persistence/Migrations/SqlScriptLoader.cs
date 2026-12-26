using System.Reflection;

namespace SchoolAttendance.Infrastructure.Persistence.Migrations;

internal static class SqlScriptLoader
{
    private static readonly Assembly CurrentAssembly = typeof(SqlScriptLoader).Assembly;

    public static string Load(string fileName)
    {
        var suffix = $".Persistence.Sql.{fileName}";
        var resourceName = CurrentAssembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(suffix, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"No se encontró el script SQL embebido: {fileName}");

        using var stream = CurrentAssembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"No se pudo abrir el script SQL embebido: {resourceName}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
