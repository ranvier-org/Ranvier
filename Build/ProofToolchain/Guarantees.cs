using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Ranvier.ProofToolchain;

public sealed partial class Runner
{
    private sealed record Theorem(string Name, string Heading, string Title, bool IsCheck);
    private IEnumerable<Theorem> Theorems(string source)
    {
        var rows = File.ReadAllLines(At(source)); string heading = "";
        for (int i = 0; i < rows.Length; i++)
        {
            var section = Regex.Match(rows[i], @"^\(\*\* \*+ (.+?) \*\)\s*$");
            if (section.Success) heading = section.Groups[1].Value;
            var match = Regex.Match(rows[i], @"^\s*(?:Theorem|Corollary)\s+([A-Za-z0-9_']+)");
            if (!match.Success) continue;
            int k = i - 1; string title = null; bool check = false;
            if (k >= 0 && rows[k].TrimEnd().EndsWith("*)", StringComparison.Ordinal))
            {
                while (k >= 0 && !rows[k].TrimStart().StartsWith("(*", StringComparison.Ordinal)) k--;
                if (k >= 0 && rows[k].TrimStart().StartsWith("(**md", StringComparison.Ordinal))
                {
                    var first = rows[k].TrimStart()[5..].Trim(); if (first == "") first = rows[k + 1].Trim();
                    var t = Regex.Match(first, @"^\*\*(.+)\*\*\s*$"); if (t.Success) title = t.Groups[1].Value;
                    check = rows[k..i].Any(l => l.Trim() == "*Check, not a guarantee.*");
                }
            }
            yield return new(match.Groups[1].Value, heading, title, check);
        }
    }
    public void Comments()
    {
        var missing = Sources().SelectMany(s => Theorems(s).Where(t => t.Title == null).Select(t => s + ": " + t.Name)).ToArray();
        if (missing.Length > 0) throw new InvalidDataException("Missing Markdown comment and bold title above:\n" + string.Join("\n", missing));
    }
    private static string Page(string source) => "Ranvier." + source["theories/".Length..^2].Replace('/', '.') + ".html";
    public void Outline(string output)
    {
        foreach (var source in Sources())
        {
            var declarations = Theorems(source).ToArray(); if (declarations.Length == 0) continue;
            var html = File.ReadAllText(Path.Combine(At(output), Page(source)));
            html = Regex.Replace(html, "<details.*?</details>", "", RegexOptions.Singleline);
            var listed = Regex.Matches(html, "vernacular\">(?:Theorem|Corollary)</span>(?:<span class=\"id\">\\s*</span>)*<span id=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet();
            var missing = declarations.Where(t => !listed.Contains(t.Name)).Select(t => t.Name).ToArray();
            if (missing.Length > 0) throw new InvalidDataException(Page(source) + " outline lacks " + string.Join(", ", missing));
        }
    }
    private static string Inline(string text) => Regex.Replace(text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"), "\u0060([^\u0060]+)\u0060", "<code>$1</code>");
    public void Overview(string output)
    {
        var parts = new List<string>(); int total = 0, falsified = 0, checks = 0;
        foreach (var source in Sources())
        {
            var found = Theorems(source).ToArray(); if (found.Length == 0) continue;
            string page = Page(source); parts.Add($"<h2><a href=\"{page}\">{source["theories/".Length..]}</a></h2>");
            string last = null;
            foreach (var t in found)
            {
                if (t.Heading != last)
                {
                    if (last != null) parts.Add("</ul>");
                    parts.Add("<h3>" + Inline(t.Heading) + "</h3>"); parts.Add("<ul class=\"guarantees\">"); last = t.Heading;
                }
                string labels = "";
                if (t.Name.EndsWith("_falsified", StringComparison.Ordinal)) { labels += " <span class=\"label falsified\">falsified</span>"; falsified++; }
                if (t.IsCheck) { labels += " <span class=\"label check\">check</span>"; checks++; }
                total++;
                parts.Add($"<li><a href=\"{page}#{t.Name}\">{Inline(t.Title.TrimEnd('.'))}</a>{labels} <code class=\"name\">{t.Name}</code></li>");
            }
            parts.Add("</ul>");
        }
        var intro = $"<p class=\"overview-intro\">{total} theorems and what each states, generated from the comments in the source. {falsified} marked <span class=\"label falsified\">falsified</span> prove a counterexample. {checks} marked <span class=\"label check\">check</span> test a definition or a single step, and are not guarantees.</p>";
        var index = Path.Combine(At(output), "index.html"); string text = File.ReadAllText(index);
        int start = text.IndexOf("<h1 class=\"title\">", StringComparison.Ordinal), end = text.IndexOf("<div class=\"footer\">", StringComparison.Ordinal);
        string result = text[..start] + "<h1 class=\"title\">Guarantees</h1>\n" + intro + "\n" + string.Join("\n", parts) + "\n" + text[end..];
        File.WriteAllText(Path.Combine(At(output), "guarantees.html"), Regex.Replace(result, "<title>.*?</title>", "<title>Guarantees</title>", RegexOptions.Singleline));
        int headingEnd = text.IndexOf("</h1>", start, StringComparison.Ordinal) + 5;
        File.WriteAllText(index, text.Insert(headingEnd, "\n<p class=\"overview-intro\"><a href=\"guarantees.html\">Guarantees overview</a>: every theorem and corollary, with what it guarantees.</p>"));
    }
    public void Docs()
    {
        Build([]);
        foreach (var source in Sources())
        {
            var glob = File.ReadLines(At(Path.ChangeExtension(source, "glob"))).FirstOrDefault();
            if (!string.Equals(glob, "DIGEST " + Convert.ToHexString(MD5.HashData(File.ReadAllBytes(At(source)))), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Stale .glob: " + source);
        }
        Comments();
        const string pin = "95e370f"; var cache = At("docs/.rocqnavi/" + pin);
        string Binary()
        {
            var bin = Path.Combine(cache, "_build/default/bin");
            return Directory.Exists(bin) ? Directory.EnumerateFiles(bin, "*.exe").FirstOrDefault() : null;
        }
        if (Binary() == null)
        {
            var switches = Start(Opam, ["switch", "list", "--short"], echo: false).Output.Split('\n', StringSplitOptions.TrimEntries);
            if (!switches.Contains("rocqnavi")) Start(Opam, ["switch", "create", "rocqnavi", "ocaml-base-compiler.4.14.2", "--no-switch"]);
            Start(Opam, ["install", "--assume-depexts", "--switch=rocqnavi", "dune", "ocamlfind", "dune-glob", "yojson"]);
            Directory.CreateDirectory(Path.GetDirectoryName(cache));
            if (!Directory.Exists(Path.Combine(cache, ".git"))) Start("git", ["clone", "--quiet", "https://github.com/affeldt-aist/rocqnavi.git", cache]);
            Start("git", ["checkout", "--quiet", pin], cache);
            Start(Opam, ["exec", "--switch=rocqnavi", "--", "dune", "build", "--root", ".", "bin"], cache);
        }
        var tool = Binary() ?? throw new FileNotFoundException("rocqnavi binary missing");
        var output = At("docs/html"); if (Directory.Exists(output)) Directory.Delete(output, true); Directory.CreateDirectory(output);
        var inputs = Directory.EnumerateFiles(At("theories"), "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f) is ".v" or ".glob").Select(f => Path.GetRelativePath(directory, f));
        Start(tool, ["-title", "Ranvier reactive core proofs", "-d", "docs/html", "-Q", "theories", "Ranvier", "-external", "https://plv.mpi-sws.org/coqdoc/stdpp", "stdpp", "-custom-css", "docs/ranvier.css", .. inputs]);
        File.Copy(At("docs/ranvier.js"), Path.Combine(output, "ranvier.js"), true);
        foreach (var file in Directory.EnumerateFiles(output, "*.html")) File.WriteAllText(file, File.ReadAllText(file).Replace("</body>", "<script src=\"ranvier.js\"></script></body>"));
        Outline(output); Overview(output);
    }
}
