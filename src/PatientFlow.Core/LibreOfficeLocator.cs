namespace PatientFlow.Core;

/// <summary>Nájde soffice.exe (LibreOffice). Premenná PATIENTFLOW_SOFFICE má prednosť.</summary>
public static class LibreOfficeLocator
{
    public static string? Find()
    {
        var env = Environment.GetEnvironmentVariable("PATIENTFLOW_SOFFICE");
        if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
        var candidates = OperatingSystem.IsWindows()
            ? new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LibreOffice", "program", "soffice.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "LibreOffice", "program", "soffice.exe"),
            }
            : new[] { "/usr/bin/soffice", "/usr/bin/libreoffice", "/usr/local/bin/soffice", "/Applications/LibreOffice.app/Contents/MacOS/soffice" };
        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// Pripraví samostatný profil LibreOffice: prezentácia na zvolenom monitore (1 = prvý), bez konzoly prezentujúceho a bez úvodných okien.
    /// Vráti URL profilu pre parameter -env:UserInstallation.
    /// </summary>
    public static string PrepareProfile(string dir, int monitorIndex)
    {
        var user = Path.Combine(dir, "user");
        Directory.CreateDirectory(user);
        var xcu = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <oor:items xmlns:oor="http://openoffice.org/2001/registry" xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
            <item oor:path="/org.openoffice.Office.Impress/MultiPaneGUI/SlideShow"><prop oor:name="Display" oor:op="fuse"><value>{monitorIndex + 1}</value></prop></item>
            <item oor:path="/org.openoffice.Office.Impress/Misc/Start"><prop oor:name="EnablePresenterScreen" oor:op="fuse"><value>false</value></prop></item>
            <item oor:path="/org.openoffice.Office.Common/Misc"><prop oor:name="ShowTipOfTheDay" oor:op="fuse"><value>false</value></prop></item>
            <item oor:path="/org.openoffice.Setup/Office"><prop oor:name="FirstStartWizardCompleted" oor:op="fuse"><value>true</value></prop></item>
            <item oor:path="/org.openoffice.Office.Common/Misc"><prop oor:name="FirstRun" oor:op="fuse"><value>false</value></prop></item>
            </oor:items>
            """;
        File.WriteAllText(Path.Combine(user, "registrymodifications.xcu"), xcu);
        return new Uri(Path.GetFullPath(dir) + Path.DirectorySeparatorChar).AbsoluteUri;
    }
}
