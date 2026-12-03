using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Ranvier.ProofToolchain;

public sealed partial class Runner(string directory)
{
    private string At(string file) => Path.GetFullPath(file, directory);
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string FromPath(string name) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Select(p => Path.Combine(p, name)).FirstOrDefault(File.Exists);
    private static string Opam => File.Exists(Path.Combine(Home, ".local/bin/opam")) ? Path.Combine(Home, ".local/bin/opam") : "opam";
    private static string Dotnet => Environment.GetEnvironmentVariable("RANVIER_DOTNET") is { Length: > 0 } configured ? configured :
        FromPath("dotnet") ?? (File.Exists(Path.Combine(Home, ".dotnet/dotnet")) ? Path.Combine(Home, ".dotnet/dotnet") : FromPath("dotnet.exe") ?? "/mnt/c/Program Files/dotnet/dotnet.exe");
    private static string[] Switch(string tool, params string[] args) => ["exec", "--switch=ranvier-proofs", "--", tool, .. args];
    private sealed record Result(int Code, string Output, string Error);
    private Result Start(string program, IEnumerable<string> args, string cwd = null, string input = null, bool require = true, bool echo = true)
    {
        var info = new ProcessStartInfo(program) { WorkingDirectory = cwd ?? directory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = input != null };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        info.Environment["OPAMYES"] = "1";
        info.Environment["PATH"] = Path.Combine(Home, ".local/bin") + Path.PathSeparator + info.Environment["PATH"];
        string gmp = Path.Combine(Home, ".local/gmp");
        if (Directory.Exists(Path.Combine(gmp, "lib"))) foreach (var (key, part) in new[] { ("CPATH", "include"), ("LIBRARY_PATH", "lib"), ("LD_LIBRARY_PATH", "lib") })
            info.Environment[key] = Path.Combine(gmp, part) + (info.Environment.TryGetValue(key, out var old) && old != "" ? ":" + old : "");
        using var child = Process.Start(info);
        var stdout = child.StandardOutput.ReadToEndAsync(); var stderr = child.StandardError.ReadToEndAsync();
        if (input != null) { child.StandardInput.Write(input); child.StandardInput.Close(); }
        child.WaitForExit();
        var r = new Result(child.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
        if (echo || require && r.Code != 0) { Console.Out.Write(r.Output); Console.Error.Write(r.Error); }
        if (require && r.Code != 0) throw new InvalidOperationException($"{program} exited with {r.Code}");
        return r;
    }
    private IEnumerable<string> Sources() => File.ReadLines(At("_CoqProject")).Where(l => l.StartsWith("theories/", StringComparison.Ordinal) && l.EndsWith(".v", StringComparison.Ordinal));
    public void Build(string[] targets)
    {
        Start(Opam, Switch("rocq", "makefile", "-f", "_CoqProject", "-o", "Makefile.rocq"));
        Start(Opam, Switch("make", ["-f", "Makefile.rocq", "-j" + Environment.ProcessorCount, .. targets]));
    }
    private const string Project = "Tools/ProofTools.fsproj";
    private void CompileTools() => Start(Dotnet, ["build", Project, "-c", "Release", "--nologo", "-v", "q"]);
    private Result Tool(IEnumerable<string> args, bool require = true, bool echo = true) => Start(Dotnet, ["Tools/bin/Release/net10.0/ProofTools.dll", .. args], require: require, echo: echo);
    public void Scenarios(string[] args) { CompileTools(); Tool(["scenarios", .. args]); }
    public void Generate(string[] args) { CompileTools(); Tool(args); }
    public void Check(string part)
    {
        if (part is not ("all" or "rocq" or "conformance")) throw new ArgumentException("Expected all, rocq or conformance");
        if (part != "conformance")
        {
            var targets = Sources().Where(s => s != "theories/Audit.v").Select(s => Path.ChangeExtension(s, "vo")).ToArray();
            if (targets.Length == 0) throw new InvalidDataException("_CoqProject has no audit inputs");
            Build(targets);
            var result = Start(Opam, Switch("rocq", "compile", "-Q", "theories", "Ranvier", "theories/Audit.v"), echo: false);
            var audit = result.Output + "\n" + result.Error;
            int expected = Regex.Matches(File.ReadAllText(At("theories/Audit.v")), @"(?m)^\s*Print Assumptions ").Count;
            if (Regex.Matches(audit, @"(?m)^Closed under the global context").Count != expected || Regex.IsMatch(audit, @"(?m)^Axioms:"))
                throw new InvalidDataException("Proof assumption audit failed:\n" + audit);
            var theories = Directory.GetFiles(At("theories"), "*.v", SearchOption.AllDirectories);
            if (theories.Length == 0) throw new InvalidDataException("No theories");
            var admission = new Regex(@"(?<![A-Za-z0-9_'])(?:Axioms?|Admitted|admit|give_up|Admit\s+Obligations)(?![A-Za-z0-9_'])|^\s*(?:(?:#\[[^\]]*\]|Local|Global|Program|Polymorphic|Monomorphic|Private|Cumulative|NonCumulative)\s*)*(?:Parameters?|Conjectures?)(?![A-Za-z0-9_'])");
            foreach (var file in theories)
            {
                int line = 0; foreach (var row in File.ReadLines(file)) { line++; if (admission.IsMatch(row)) throw new InvalidDataException($"{file}:{line}: {row}"); }
            }
            var names = Regex.Matches(File.ReadAllText(At("theories/Conformance/Expected.v")), @"(?m)^Definition exp_([A-Za-z0-9_]+) ");
            if (names.Count == 0) throw new InvalidDataException("No conformance expectations");
            var statements = File.ReadAllText(At("theories/Conformance/Check.v")).Replace("\r", "");
            foreach (Match match in names)
            {
                var name = match.Groups[1].Value;
                if (!Regex.IsMatch(statements, @"(?m)^Example check_" + name + "( |$)") || !Regex.IsMatch(statements, @"(?m)Some exp_" + name + @"\.$"))
                    throw new InvalidDataException("Missing conformance check for " + name);
            }
            var scratch = Directory.CreateTempSubdirectory();
            try
            {
                foreach (var f in new[] { "engine.ml", "engine.mli" }) File.Delete(At(f));
                Start(Opam, Switch("rocq", "compile", "-Q", "theories", "Ranvier", "-noglob", "-o", Path.Combine(scratch.FullName, "Extract.vo"), "theories/Extract.v"));
                foreach (var f in new[] { "engine.ml", "engine.mli" }) EqualFiles(At("differential/" + f), At(f));
            }
            finally { scratch.Delete(true); }
        }
        if (part != "rocq")
        {
            CompileTools();
            string tmp = "conformance/.Expected." + Guid.NewGuid().ToString("N");
            try { Tool(["scenarios", tmp]); EqualFiles(At("theories/Conformance/Expected.v"), At(tmp)); } finally { File.Delete(At(tmp)); }
            Differential(200, 1);
        }
        Console.WriteLine("Proof audit passed.");
    }
    private static void EqualFiles(string expected, string actual)
    {
        if (!File.ReadAllBytes(expected).AsSpan().SequenceEqual(File.ReadAllBytes(actual))) throw new InvalidDataException("Output differs from " + expected);
    }
    public void Site()
    {
        Build([]); Comments();
        var site = At("site"); Directory.CreateDirectory(Path.Combine(site, ".work"));
        string rocq = Opam + " exec --switch=ranvier-proofs -- rocq";
        if (Dotnet.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) rocq = "wsl.exe -d " + (Environment.GetEnvironmentVariable("WSL_DISTRO_NAME") ?? "Ubuntu") + " -- " + rocq;
        Start(Dotnet, ["build", "-c", "Release", "--nologo", "-v", "q"], site);
        Start(Dotnet, ["run", "-c", "Release", "--no-build", "--", "rocq-capture", "--rocq", rocq, "--out", ".work/facts.json"], site);
        Start(Dotnet, ["run", "-c", "Release", "--no-build", "--", "build", "--strict"], site);
    }
}
