using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// A source-only build tool. It never installs or starts the desktop application,
// changes system settings, uses credentials, or contacts a server.
internal static class Program
{
    private static readonly string[] ScriptFiles =
    {
        "Install-ProGo.ps1", "Uninstall-ProGo.ps1", "Update-ProGo.ps1",
        "Update-ProGo.Core.ps1", "Restore-ProGoBackup.ps1", "Show-ProGo.ps1",
        "Start-ProGo.ps1", "Repair-ProGo.ps1", "Enable-HomeVpnFirewall.ps1",
        "Install-SmartRoutingEngine.ps1"
    };
    private static readonly string[] ServerFiles =
    {
        "ikev2_relay.py", "install-ikev2-relay.sh", "make_home_profile.py",
        "home_vpn_setup.py", "profile_share_setup.py", "profile_share.py",
        "qrcodegen.py", "QR_LICENSE.txt"
    };
    private static readonly string[] Generated =
    {
        "ProGo.exe", "ProGo.ico", "tools/ProGoSmartRoutingHost.exe"
    };
    private static readonly string[] DesktopReferences =
    {
        "System.dll", "System.Core.dll", "System.Security.dll", "System.Xml.dll",
        "System.Drawing.dll", "System.Windows.Forms.dll", "System.Web.Extensions.dll"
    };

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1)
                throw new ArgumentException("Usage: dotnet run --project tools/ProGo.Build -- verify-source|self-test|build|compare");
            if (args[0] == "self-test") { SelfTest(); return 0; }
            var root = FindRoot(Directory.GetCurrentDirectory());
            var files = InputFiles(root);
            var version = ReadVersion(root);
            var sources = Directory.GetFiles(Path.Combine(root, "src"), "*.cs").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
            if (sources.Length == 0) throw new InvalidDataException("No C# sources found.");
            foreach (var source in sources) RequireRegularFile(source);
            switch (args[0])
            {
                case "verify-source":
                    Console.WriteLine($"Validated version {version}, {sources.Length} C# files, {files.Count} package resources.");
                    return 0;
                case "build":
                    Build(root, version, sources, files);
                    return 0;
                case "compare":
                    ComparePackages(Path.Combine(root, "release"), Path.Combine(root, "build", "csharp-release"), files);
                    Console.WriteLine("Package inventory and unchanged resources match; generated binaries present. Functional acceptance is separate.");
                    return 0;
                default: throw new ArgumentException("Unknown build command.");
            }
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }

    private static string FindRoot(string start)
    {
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "VERSION")) && File.Exists(Path.Combine(dir.FullName, "src", "Program.cs")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Run this command inside the ProGo source checkout.");
    }

    private static string ReadVersion(string root)
    {
        var path = Path.Combine(root, "VERSION"); RequireRegularFile(path);
        var version = File.ReadAllText(path).Trim();
        if (!Regex.IsMatch(version, @"\A\d+\.\d+\.\d+\z") || !Version.TryParse(version, out var v)
            || v.Major > 65534 || v.Minor > 65534 || v.Build > 65534)
            throw new InvalidDataException("VERSION must be a three-part .NET assembly version.");
        return version;
    }

    // Explicit allowlist, not a recursive copy of the repository or user data.
    private static Dictionary<string, string> InputFiles(string root)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string source, string destination)
        {
            var path = Path.Combine(root, source.Replace('/', Path.DirectorySeparatorChar));
            RequireRegularFile(path);
            files.Add(destination, path);
        }
        Add("README.md", "README.md"); Add("LICENSE.md", "LICENSE.md"); Add("VERSION", "VERSION");
        Add("docs/SMART_ROUTING.md", "docs/SMART_ROUTING.md");
        Add("docs/HOME_IKEV2.md", "scripts/home-vpn/HOME_IKEV2.md");
        foreach (var name in ScriptFiles) Add("scripts/" + name, "scripts/" + name);
        foreach (var name in ServerFiles) Add("server/" + name, "scripts/home-vpn/server/" + name);
        return files;
    }

    private static void RequireRegularFile(string path)
    {
        if (!File.Exists(path) || (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new IOException("Required regular source file is missing or linked: " + Path.GetFileName(path));
    }

    private static void RequireOrdinaryDirectory(string path)
    {
        var info = Directory.CreateDirectory(path);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Refusing a linked build directory.");
    }

    private static void Build(string root, string version, string[] sources, Dictionary<string, string> files)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows is required for the native .NET Framework compiler and icon rendering.");
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var csc = Path.Combine(windows, "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe");
        RequireRegularFile(csc);
        var build = Path.Combine(root, "build"); RequireOrdinaryDirectory(build);
        var output = Path.Combine(build, "csharp-release");
        if (Directory.Exists(output) || File.Exists(output))
            throw new IOException("build/csharp-release already exists; preserve or move it before another build.");
        var stage = Path.Combine(build, "csharp-stage-" + Guid.NewGuid().ToString("N"));
        var package = Path.Combine(stage, "package");
        try
        {
            RequireOrdinaryDirectory(stage); Directory.CreateDirectory(package);
            var iconWriter = Path.Combine(stage, "WriteIcon.cs");
            File.WriteAllText(iconWriter, "internal static class WriteIcon { private static void Main(string[] args) { ProGo.BrandIcon.WriteIcon(args[0]); } }", new UTF8Encoding(true));
            var iconExe = Path.Combine(stage, "WriteIcon.exe");
            Compile(csc, iconExe, "exe", new[] { "System.dll", "System.Drawing.dll" },
                new[] { iconWriter, Path.Combine(root, "src", "BrandIcon.cs") });
            var icon = Path.Combine(package, "ProGo.ico");
            Run(iconExe, new[] { icon });
            var versionSource = Path.Combine(stage, "VersionInfo.cs");
            File.WriteAllText(versionSource, AssemblyInfo(version), new UTF8Encoding(true));
            Compile(csc, Path.Combine(package, "ProGo.exe"), "winexe", DesktopReferences,
                sources.Append(versionSource), new[] { "/main:ProGo.Program", "/win32icon:" + icon });
            Directory.CreateDirectory(Path.Combine(package, "tools"));
            Compile(csc, Path.Combine(package, "tools", "ProGoSmartRoutingHost.exe"), "exe",
                new[] { "System.dll", "System.Core.dll", "System.Web.Extensions.dll" },
                new[] { Path.Combine(root, "src", "SmartRoutingHost.cs"), Path.Combine(root, "src", "SmartRoutingPolicyValidator.cs") });
            foreach (var (destination, source) in files)
            {
                var target = Path.Combine(package, destination.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target);
            }
            ValidatePackage(package, files);
            Directory.Move(package, output);
            Console.WriteLine("C# build complete: build/csharp-release. No installation or release publication performed.");
        }
        finally
        {
            // Only our uniquely named staging directory; never delete existing release/build data.
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
        }
    }

    private static string AssemblyInfo(string version) => "using System.Reflection;\n" +
        "[assembly: AssemblyTitle(\"ProGo\")]\n[assembly: AssemblyDescription(\"Local proxy, home VPN and encrypted vault\")]\n" +
        "[assembly: AssemblyProduct(\"ProGo\")]\n[assembly: AssemblyVersion(\"" + version + ".0\")]\n" +
        "[assembly: AssemblyFileVersion(\"" + version + ".0\")]\n";

    private static void Compile(string compiler, string output, string target, IEnumerable<string> references,
        IEnumerable<string> sources, IEnumerable<string>? additional = null)
    {
        var args = new List<string> { "/nologo", "/target:" + target, "/optimize+", "/codepage:65001", "/utf8output", "/out:" + output };
        args.AddRange(references.Select(x => "/reference:" + x));
        if (additional != null) args.AddRange(additional);
        args.AddRange(sources);
        Run(compiler, args);
    }

    private static void Run(string file, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start build process.");
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException(Path.GetFileName(file) + " exited with " + process.ExitCode);
    }

    private static void ValidatePackage(string package, Dictionary<string, string> files)
    {
        var expected = new HashSet<string>(files.Keys.Concat(Generated), StringComparer.OrdinalIgnoreCase);
        var actual = Directory.GetFiles(package, "*", SearchOption.AllDirectories)
            .Select(x => Path.GetRelativePath(package, x).Replace('\\', '/')).ToArray();
        if (actual.Length != expected.Count || !expected.SetEquals(actual)) throw new InvalidDataException("Unexpected or missing package files.");
        foreach (var entry in actual)
        {
            var path = Path.Combine(package, entry.Replace('/', Path.DirectorySeparatorChar)); RequireRegularFile(path);
            if (new FileInfo(path).Length == 0) throw new InvalidDataException("Empty package file: " + entry);
            if (files.TryGetValue(entry, out var original) && !Digest(path).SequenceEqual(Digest(original)))
                throw new InvalidDataException("Resource changed during build: " + entry);
            if (entry.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                using var reader = File.OpenRead(path);
                if (reader.ReadByte() != 'M' || reader.ReadByte() != 'Z') throw new InvalidDataException("Invalid executable header: " + entry);
            }
        }
    }

    private static byte[] Digest(string path) { using var stream = File.OpenRead(path); return SHA256.HashData(stream); }
    private static void ComparePackages(string legacy, string candidate, Dictionary<string, string> files)
    {
        ValidatePackage(legacy, files); ValidatePackage(candidate, files);
    }

    private static void SelfTest()
    {
        var temp = Path.Combine(Path.GetTempPath(), "progo-build-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var source = Path.Combine(temp, "resource.txt"); File.WriteAllText(source, "fixture");
            var package = Path.Combine(temp, "package"); Directory.CreateDirectory(Path.Combine(package, "tools"));
            File.Copy(source, Path.Combine(package, "resource.txt"));
            File.WriteAllText(Path.Combine(package, "ProGo.ico"), "icon-fixture");
            foreach (var exe in Generated.Where(x => x.EndsWith(".exe"))) File.WriteAllBytes(Path.Combine(package, exe), new byte[] { 77, 90 });
            var files = new Dictionary<string, string> { ["resource.txt"] = source };
            ValidatePackage(package, files);
            File.WriteAllText(Path.Combine(package, "resource.txt"), "changed"); ExpectInvalid(() => ValidatePackage(package, files));
            File.Copy(source, Path.Combine(package, "resource.txt"), true);
            File.WriteAllText(Path.Combine(package, "unexpected.txt"), "extra"); ExpectInvalid(() => ValidatePackage(package, files));
            File.Delete(Path.Combine(package, "unexpected.txt"));
            File.Delete(Path.Combine(package, "ProGo.exe")); ExpectInvalid(() => ValidatePackage(package, files));
            File.WriteAllText(Path.Combine(temp, "VERSION"), "1.2.3"); if (ReadVersion(temp) != "1.2.3") throw new Exception("Version check failed.");
            File.WriteAllText(Path.Combine(temp, "VERSION"), "1.2.999999"); ExpectInvalid(() => ReadVersion(temp));
            Console.WriteLine("PASS: valid manifest, changed resource, extra file, missing file, valid version, out-of-range version.");
        }
        finally { Directory.Delete(temp, true); }
    }

    private static void ExpectInvalid(Action action)
    {
        try { action(); } catch (InvalidDataException) { return; }
        throw new Exception("Expected invalid input to be rejected.");
    }
}
