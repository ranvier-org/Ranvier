using System.Globalization;

namespace Ranvier.ProofToolchain;

public sealed partial class Runner
{
    public void Differential(int count, int seed)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        string work = At("differential/.run." + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(work);
        string fuel = Environment.GetEnvironmentVariable("RANVIER_DIFF_FUEL") ?? "2000";
        string mode = Environment.GetEnvironmentVariable("RANVIER_SKIP_MODE") ?? "off";
        string W(string f) => Path.Combine(work, f);
        var rel = Path.GetRelativePath(directory, work);
        try
        {
            CompileTools();
            foreach (var f in new[] { "engine.ml", "engine.mli", "driver.ml" }) File.Copy(At("differential/" + f), W(f));
            string[] compile = ["-w", "-a", "engine.mli", "engine.ml", "driver.ml", "-o", "driver"];
            if (FromPath("ocamlopt") != null) Start("ocamlopt", compile, work);
            else Start(Opam, Switch("ocamlopt", compile), work);
            string[] model = null;
            string[] Model()
            {
                if (model != null) return model;
                var shell = Start("bash", ["-c", "ulimit -s unlimited 2>/dev/null || ulimit -s \"$(ulimit -Hs)\"; exec \"$@\"", "run-model", W("driver"), fuel, mode], work, File.ReadAllText(W("programs.txt")), echo: false);
                model = shell.Output.Replace("\r", "").TrimEnd('\n').Split('\n');
                return model;
            }
            var args = new[] { "generate", count.ToString(), seed.ToString(), rel };
            int fatal = 0;
            while (true)
            {
                File.Delete(W("current.txt"));
                var result = Tool(args, require: false, echo: false);
                if (result.Code == 0) break;
                var log = result.Error + "\n" + result.Output;
                if (!File.Exists(W("current.txt")) || !int.TryParse(File.ReadAllText(W("current.txt")), out int i)) throw new InvalidDataException("Generator exited without recording a program: " + log);
                var reason = log.Split('\n').FirstOrDefault(s => s.StartsWith("watchdog:") || s.StartsWith("Stack overflow"));
                if (reason == null) throw new InvalidDataException($"Generator failed at seed {seed}, program {i}: " + log);
                if (i < 0 || i >= count) throw new InvalidDataException("Invalid program index " + i);
                File.AppendAllText(W("fsharp.txt"), $"{i}\tfatal\t\t\t\t\n");
                if (Model()[i].Split('\t')[1] != "none") throw new InvalidDataException($"F# stopped at seed {seed}, program {i}, but the model finished");
                Console.WriteLine($"fatal on both sides: seed {seed}, program {i} ({reason})\nprogram: {File.ReadAllLines(W("programs.txt"))[i]}");
                if (++fatal * 20 >= count) throw new InvalidDataException("Too many fatal programs");
                if (i + 1 == count) break;
                args = ["run", rel, (i + 1).ToString()];
            }
            var actual = File.ReadAllLines(W("fsharp.txt")).Select(s => s.Split('\t')).ToDictionary(r => int.Parse(r[0]));
            var modelRows = Model().Select(s => s.Split('\t')).ToDictionary(r => int.Parse(r[0]));
            var programs = File.ReadAllLines(W("programs.txt"));
            if (actual.Count != count || modelRows.Count != count) throw new InvalidDataException($"Expected {count} programs, F# reported {actual.Count}, model {modelRows.Count}");
            var covered = new Dictionary<string, int>(); int compared = 0, budget = 0, excluded = 0;
            for (int i = 0; i < count; i++)
            {
                var f = actual[i]; var o = modelRows[i];
                void Fail(string why) => throw new InvalidDataException($"{why} at seed {seed}, program {i}\nprogram: {programs[i]}\nF#: {string.Join("\t", f)}\nmodel: {string.Join("\t", o)}");
                switch (f[1])
                {
                    case "harness": case "stuck": Fail("F# " + f[1]); break;
                    case "excluded": excluded++; continue;
                    case "fatal": continue;
                    case "budget": if (o[1] != "none") Fail("The model finished after the F# exceeded its budget"); budget++; continue;
                }
                if (o[1] == "none" || !f.Skip(2).Take(3).SequenceEqual(o.Skip(2).Take(3))) Fail("Trace or end states differ");
                compared++;
                foreach (var item in f[5].Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var pair = item.Split('='); covered[pair[0]] = covered.GetValueOrDefault(pair[0]) + int.Parse(pair[1]);
                }
            }
            Console.WriteLine($"seed {seed}, fuel {fuel}: {compared} programs compared; {budget} budget skips, {fatal} fatal, {excluded} excluded");
            if ((fatal + budget) * 20 >= count || excluded > count / 100 || compared == 0) throw new InvalidDataException("Differential generator limits exceeded");
            foreach (var line in File.ReadLines(W("floors.txt")))
            {
                var row = line.Split('\t'); int floor = (int)(double.Parse(row[1], CultureInfo.InvariantCulture) * count / 2000);
                var hits = covered.GetValueOrDefault(row[0]); Console.WriteLine($"coverage: {row[0]}: {hits} (floor {floor})");
                if (count >= 200 && hits < floor) throw new InvalidDataException($"Coverage below floor at {row[0]}");
            }
            Console.Write(File.ReadAllText(W("stats.txt")));
        }
        finally { Directory.Delete(work, true); }
    }
}
