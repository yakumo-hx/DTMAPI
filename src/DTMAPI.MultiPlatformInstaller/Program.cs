using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace DTMAPI.MultiPlatformInstaller;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        InstallerText.Chinese = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
        string? action = null, explicitGame = null;
        for (int i = 0; i < args.Length; i++)
        {
            string option = args[i].ToLowerInvariant();
            if (option is "--help" or "-h" or "help") { Console.WriteLine(InstallerText.Usage); return 0; }
            if (option == "--game-path" && i + 1 < args.Length) explicitGame = args[++i];
            else if (action == null && option is "install" or "uninstall" or "export-logs") action = option;
            else { Error(InstallerText.Usage); return 2; }
        }

        bool menu = action == null;
        Console.WriteLine(InstallerText.LookingForGame);
        try
        {
            var host = PlatformEnvironment.DetectHost();
            var root = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            if (OperatingSystem.IsLinux() && root.EndsWith("/Content/DTMAPIInstaller/hosts/linux-x64", StringComparison.Ordinal))
                root = Path.GetFullPath(Path.Combine(root, "../../../.."));
            string? game = explicitGame ?? PlatformEnvironment.FindGame(root);
            if (game == null) { Prompt(InstallerText.GameNotFound); Console.WriteLine(InstallerText.GameNotFoundHow); }
            while (game == null || !File.Exists(Path.Combine(game, "DolocTown.exe")))
            {
                if (game != null)
                {
                    Error(InstallerText.NotAGameFolder(game));
                    if (explicitGame != null && action != null) return 2;
                    Console.WriteLine(InstallerText.GameNotFoundHow);
                }
                string? line = Console.ReadLine();
                if (line == null) return 2;
                game = line.Trim().Trim('"', '\'');
            }
            game = Path.TrimEndingDirectorySeparator(Path.GetFullPath(game));
            if (action != null) return Run(action, root, game, host);
            while (true)
            {
                string version = typeof(Program).Assembly.GetName().Version!.ToString(3);
                string? installed = InstalledVersion(game);
                string first = installed == null ? InstallerText.MenuInstall(version) :
                    installed == version ? InstallerText.MenuReinstall(version) : InstallerText.MenuUpdate(version);
                string status = installed == null ? InstallerText.NotInstalled :
                    installed == "" ? InstallerText.InstalledUnknownVersion : InstallerText.InstalledVersion(installed);
                Console.WriteLine("\n" + InstallerText.Title(version) + "\n");
                int label = Math.Max(InstallerText.GameLocation.Length, InstallerText.CurrentState.Length);
                Console.WriteLine($"  {InstallerText.GameLocation.PadRight(label)}   {game}");
                Console.WriteLine($"  {InstallerText.CurrentState.PadRight(label)}   {status}\n");
                Console.WriteLine($"  1  {first}\n  2  {InstallerText.MenuUninstall}\n  3  {InstallerText.MenuExportLogs}");
                Console.WriteLine($"  4  {InstallerText.MenuLanguage}\n  0  {InstallerText.MenuExit}\n");
                Console.Write(InstallerText.MenuPrompt);
                string? choice = Console.ReadLine()?.Trim();
                if (choice is "0" or null) return 0;
                if (choice == "4") { InstallerText.Chinese = !InstallerText.Chinese; continue; }
                action = choice switch { "1" => "install", "2" => "uninstall", "3" => "export-logs", _ => null };
                if (action == null) { Prompt(InstallerText.MenuInvalid); continue; }
                int result = Run(action, root, game, host);
                Console.WriteLine(InstallerText.BackToMenu);
                if (Console.ReadLine() == null) return result;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Error(InstallerText.Unexpected);
            Console.WriteLine(InstallerText.Reason(InstallerText.SystemMessage(ex)));
            Console.WriteLine(InstallerText.UnexpectedHow);
            // 双击打开的窗口一退出就关，先让玩家看完。
            if (menu) { Console.WriteLine(InstallerText.PressEnterToClose); Console.ReadLine(); }
            return 3;
        }
    }

    internal static string? InstalledVersion(string game)
    {
        string state = Path.Combine(game, "DTMAPI/install-state.json");
        if (!File.Exists(state))
            return File.Exists(Path.Combine(game, RuntimePackageFiles.RuntimeDirectory, "DTMAPI.Core.dll")) ? "" : null;
        try
        {
            using var data = JsonDocument.Parse(File.ReadAllBytes(state));
            return data.RootElement.ValueKind == JsonValueKind.Object &&
                data.RootElement.TryGetProperty("DTMAPIVersion", out var version) && version.ValueKind == JsonValueKind.String
                ? version.GetString() : "";
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return ""; }
    }

    private static int Run(string action, string root, string game, HostKind host)
    {
        if (action == "export-logs") return ExportLogsAction.Run(game, host);
        Console.WriteLine(InstallerText.CheckingGame);
        while (PlatformEnvironment.IsRunning(game))
        {
            Prompt(InstallerText.GameRunning);
            Console.WriteLine(InstallerText.GameRunningHow);
            if (Console.ReadLine() == null) return 3;
        }
        return action == "install" ? InstallAction.Run(root, game, host) : UninstallAction.Run(game);
    }

    internal static void Success(string line) => Color(line, ConsoleColor.Green);
    internal static void Prompt(string line) => Color(line, ConsoleColor.Yellow);
    internal static void Error(string line) => Color(line, ConsoleColor.Red);
    private static void Color(string line, ConsoleColor color)
    {
        Console.ForegroundColor = color;
        Console.WriteLine(line);
        Console.ResetColor();
    }
}
