namespace PatientFlow.Core;

/// <summary>Adresáre aplikácie. Na Windows C:\ProgramData\PatientFlow, inde ./data alebo PATIENTFLOW_DATA.</summary>
public sealed class DataPaths
{
    public DataPaths(string root)
    {
        Root = Path.GetFullPath(root);
    }

    public string Root { get; }
    public string Database => Path.Combine(Root, "patientflow.db");
    public string Media => Path.Combine(Root, "media");
    public string Previews => Path.Combine(Root, "media", "previews");
    public string Import => Path.Combine(Root, "import");
    public string ImportErrors => Path.Combine(Root, "import", "chyby");
    public string Archive => Path.Combine(Root, "archiv");
    public string Errors => Path.Combine(Root, "chyby");
    public string Backup => Path.Combine(Root, "backup");
    public string Logs => Path.Combine(Root, "logs");

    public void EnsureCreated()
    {
        foreach (var d in new[] { Root, Media, Previews, Import, ImportErrors, Archive, Errors, Backup, Logs })
            Directory.CreateDirectory(d);
    }

    public static DataPaths Default()
    {
        var env = Environment.GetEnvironmentVariable("PATIENTFLOW_DATA");
        if (!string.IsNullOrWhiteSpace(env)) return new DataPaths(env);
        if (OperatingSystem.IsWindows())
            return new DataPaths(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PatientFlow"));
        return new DataPaths(Path.Combine(AppContext.BaseDirectory, "data"));
    }
}
