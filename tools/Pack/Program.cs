using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// StashBoard packager: builds the DLL, makes the Thunderstore zip of a test or release build and lays it out in the
// work folder (<work>\<version>_work\<label>\), the way the builds so far were laid out.
//
//   dotnet run --project tools/Pack -- <label> [--backup-stash] [--no-build] [--force] [--work <dir>]
//
// <label>  1.3.0-a1  test build: manifest version "1.3.0-a1", description "TEST 1.3.0-a1 - ...",
//                    CHANGELOG heading "## 1.3.0 (test 1.3.0-a1)"; zip StashBoard-1.3.0-a1-test.zip
//                    (no "## 1.3.0" section in package\CHANGELOG.md yet: the test zip gets an empty one)
//          1.3.0     release: package\ files as they are (the CHANGELOG heading must be "## 1.3.0 - YYYY-MM-DD");
//                    zip StashBoard-1.3.0.zip
//          It must equal VersionLabel in src\Plugin.cs, and be Version or Version-<letter><number>.
// --backup-stash  first copy the saves every profile shares to <work>\stash_backups\<date_time>_<label>テスト前\:
//                 StashBoard's stash.json, deleted.json, ammo.json and bags.json, and the SafehouseProgression folder
//                 (Documents\My Games\H3VR\SafehouseProgressionModeFeat1: its hideouts are saved there for every profile,
//                 and a test in one profile overwrote another's hideout on 2026-12-07)
// --no-build      use bin\StashBoard.dll as it is
// --force         write into an output folder that already exists
// --work <dir>    the work folder (default: env STASHBOARD_WORK, else G:\倉庫\H3VR_mod\Stashboard)
internal static class Program
{
	private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false); // no BOM: Thunderstore rejects a manifest with one

	private static int Main(string[] args)
	{
		try { Console.OutputEncoding = Encoding.UTF8; } catch { }
		try { return Run(args); }
		catch (Exception ex)
		{
			Console.Error.WriteLine("ERROR: " + ex.Message);
			return 1;
		}
	}

	private static int Run(string[] args)
	{
		string label = null, work = Environment.GetEnvironmentVariable("STASHBOARD_WORK");
		bool backup = false, noBuild = false, force = false;
		for (int i = 0; i < args.Length; i++)
		{
			string a = args[i];
			if (a == "--backup-stash") backup = true;
			else if (a == "--no-build") noBuild = true;
			else if (a == "--force") force = true;
			else if (a == "--work" && i + 1 < args.Length) work = args[++i];
			else if (a.StartsWith("-")) throw new Exception("unknown option: " + a);
			else if (label == null) label = a;
			else throw new Exception("give one label only");
		}
		if (label == null)
		{
			Console.Error.WriteLine("usage: dotnet run --project tools/Pack -- <label> [--backup-stash] [--no-build] [--force] [--work <dir>]");
			return 2;
		}
		if (string.IsNullOrEmpty(work)) work = @"G:\倉庫\H3VR_mod\Stashboard";

		string root = FindRoot();
		string plugin = File.ReadAllText(Path.Combine(root, "src", "Plugin.cs"));
		string version = One(plugin, @"const string Version\s*=\s*""([^""]+)""", "Version in src/Plugin.cs");
		string vlabel = One(plugin, @"const string VersionLabel\s*=\s*""([^""]+)""", "VersionLabel in src/Plugin.cs");
		if (vlabel != label) throw new Exception("VersionLabel in src/Plugin.cs is \"" + vlabel + "\", not \"" + label + "\". Change it first.");
		if (!Regex.IsMatch(label, "^" + Regex.Escape(version) + "(-[a-z][0-9]+)?$"))
			throw new Exception("label \"" + label + "\" must be \"" + version + "\" or \"" + version + "-a1\" style (Version in src/Plugin.cs is " + version + ").");
		bool test = label != version;
		string outDir = Path.Combine(work, version + "_work", label);
		if (Directory.Exists(outDir) && !force) throw new Exception("the folder already exists: " + outDir + "  (use --force to write into it)");

		if (backup) BackupStash(work, label);

		string dll = Path.Combine(root, "bin", "StashBoard.dll");
		if (!noBuild)
		{
			Console.WriteLine("Building ...");
			int code = RunProcess("dotnet", "build \"" + Path.Combine(root, "StashBoard.csproj") + "\" -c Release -nologo -v q", root, true);
			if (code != 0) throw new Exception("the build failed (dotnet build exit code " + code + ").");
		}
		if (!File.Exists(dll)) throw new Exception("bin/StashBoard.dll not found. Build first.");
		DateTime newestSrc = DateTime.MinValue;
		foreach (string f in Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
			if (File.GetLastWriteTimeUtc(f) > newestSrc) newestSrc = File.GetLastWriteTimeUtc(f);
		if (File.GetLastWriteTimeUtc(dll) < newestSrc) Console.WriteLine("WARNING: bin/StashBoard.dll is older than the newest file in src/.");

		// package files
		string pkg = Path.Combine(root, "package");
		string manifest = File.ReadAllText(Path.Combine(pkg, "manifest.json"));
		manifest = ReplaceOne(manifest, "(\"version_number\"\\s*:\\s*\")[^\"]*(\")", "${1}" + label + "${2}", "version_number in package/manifest.json");
		if (test) manifest = ReplaceOne(manifest, "(\"description\"\\s*:\\s*\")", "${1}TEST " + label + " - ", "description in package/manifest.json");
		string desc = One(manifest, "\"description\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", "description");
		if (!test && desc.Length > 250) throw new Exception("the manifest description is " + desc.Length + " characters; Thunderstore allows 250.");

		string changelog = File.ReadAllText(Path.Combine(pkg, "CHANGELOG.md"));
		Match h = new Regex("^## " + Regex.Escape(version) + "\\b[^\\r\\n]*", RegexOptions.Multiline).Match(changelog);
		string testHead = "## " + version + " (test " + label + ")";
		if (test && h.Success)
			changelog = changelog.Substring(0, h.Index) + testHead + changelog.Substring(h.Index + h.Length);
		else if (test)
		{
			// no section for this version yet: an empty one above the newest, so the test build still says what it is
			Match first = new Regex("^## ", RegexOptions.Multiline).Match(changelog);
			string nl = changelog.Contains("\r\n") ? "\r\n" : "\n";
			int at = first.Success ? first.Index : changelog.Length;
			changelog = changelog.Substring(0, at) + testHead + nl + nl + changelog.Substring(at);
			Console.WriteLine("Note: package/CHANGELOG.md has no \"## " + version + "\" section yet; the test zip gets an empty one.");
		}
		else if (!h.Success) throw new Exception("package/CHANGELOG.md has no \"## " + version + "\" section yet.");
		else if (!Regex.IsMatch(h.Value, "^## " + Regex.Escape(version) + " - [0-9]{4}-[0-9]{2}-[0-9]{2}\\s*$"))
			throw new Exception("for a release the CHANGELOG heading must be \"## " + version + " - YYYY-MM-DD\" (it is \"" + h.Value.Trim() + "\").");

		// output folder
		Directory.CreateDirectory(Path.Combine(outDir, "src"));

		string zipName = "StashBoard-" + label + (test ? "-test" : "") + ".zip";
		string zipPath = Path.Combine(outDir, zipName);
		if (File.Exists(zipPath)) File.Delete(zipPath);
		using (FileStream fs = File.Create(zipPath))
		using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Create))
		{
			Add(z, "manifest.json", Utf8.GetBytes(manifest));
			Add(z, "icon.png", File.ReadAllBytes(Path.Combine(pkg, "icon.png")));
			Add(z, "README.md", File.ReadAllBytes(Path.Combine(pkg, "README.md")));
			Add(z, "CHANGELOG.md", Utf8.GetBytes(changelog));
			Add(z, "LICENSE", File.ReadAllBytes(Path.Combine(root, "LICENSE")));
			Add(z, "StashBoard.dll", File.ReadAllBytes(dll));
		}
		File.Copy(dll, Path.Combine(outDir, "StashBoard-" + label + ".dll"), true);
		string srcRoot = Path.Combine(root, "src");
		foreach (string f in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
		{
			string to = Path.Combine(Path.Combine(outDir, "src"), f.Substring(srcRoot.Length).TrimStart('\\', '/'));
			Directory.CreateDirectory(Path.GetDirectoryName(to));
			File.Copy(f, to, true);
		}

		string sha;
		using (SHA256 s = SHA256.Create()) sha = BitConverter.ToString(s.ComputeHash(File.ReadAllBytes(dll))).Replace("-", "").ToLowerInvariant();
		string commit = Git(root, "rev-parse --short HEAD");
		string dirty = Git(root, "status --porcelain");
		StringBuilder b = new StringBuilder();
		b.AppendLine("StashBoard " + label + (test ? " (test build)" : " (release)") + " - " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
		b.AppendLine("DLL sha256: " + sha);
		b.AppendLine("Source: git " + (commit ?? "(no git)") + (string.IsNullOrEmpty(dirty) ? "" : " + uncommitted changes"));
		b.AppendLine();
		b.AppendLine("Files:");
		b.AppendLine("- " + zipName + "   Thunderstore package (manifest " + label + ", icon, README, CHANGELOG, LICENSE, DLL)");
		b.AppendLine("- StashBoard-" + label + ".dll");
		b.AppendLine("- src\\   the source this was built from");
		File.WriteAllText(Path.Combine(outDir, "BUILD-" + label + ".txt"), b.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n"), Utf8);

		Console.WriteLine("Made " + zipPath);
		Console.WriteLine("DLL sha256 " + sha.Substring(0, 16) + "  (" + new FileInfo(dll).Length + " bytes)");
		return 0;
	}

	private static void BackupStash(string work, string label)
	{
		string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		string stash = Path.Combine(home, "AppData", "LocalLow", "RUST LTD", "Hot Dogs Horseshoes and Hand Grenades", "StashBoard", "stash.json");
		if (!File.Exists(stash)) throw new Exception("stash.json not found: " + stash);
		string dir = Path.Combine(work, "stash_backups", DateTime.Now.ToString("yyyy-MM-dd_HHmm") + "_" + label + "テスト前");
		Directory.CreateDirectory(dir);
		File.Copy(stash, Path.Combine(dir, "stash.json"), true);
		foreach (string name in new[] { "deleted.json", "ammo.json", "bags.json" })
		{
			string f = Path.Combine(Path.GetDirectoryName(stash), name);
			if (File.Exists(f)) File.Copy(f, Path.Combine(dir, name), true);
		}
		Console.WriteLine("Stash backed up to " + dir);

		string safehouse = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "H3VR", "SafehouseProgressionModeFeat1");
		if (Directory.Exists(safehouse))
		{
			int n = CopyFolder(safehouse, Path.Combine(dir, "SafehouseProgressionModeFeat1"));
			Console.WriteLine("SafehouseProgression saves backed up too (" + n + " file(s))");
		}
	}

	private static int CopyFolder(string from, string to)
	{
		int n = 0;
		Directory.CreateDirectory(to);
		foreach (string f in Directory.GetFiles(from)) { File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true); n++; }
		foreach (string d in Directory.GetDirectories(from)) n += CopyFolder(d, Path.Combine(to, Path.GetFileName(d)));
		return n;
	}

	private static void Add(ZipArchive z, string name, byte[] data)
	{
		ZipArchiveEntry e = z.CreateEntry(name, CompressionLevel.Optimal);
		using (Stream s = e.Open()) s.Write(data, 0, data.Length);
	}

	private static string FindRoot()
	{
		string d = Directory.GetCurrentDirectory();
		while (d != null)
		{
			if (File.Exists(Path.Combine(d, "StashBoard.csproj"))) return d;
			d = Path.GetDirectoryName(d);
		}
		throw new Exception("StashBoard.csproj not found in this folder or above it. Run from the repository.");
	}

	private static string One(string text, string pattern, string what)
	{
		Match m = Regex.Match(text, pattern);
		if (!m.Success) throw new Exception(what + " not found.");
		return m.Groups[1].Value;
	}

	private static string ReplaceOne(string text, string pattern, string replacement, string what)
	{
		Regex r = new Regex(pattern);
		if (r.Matches(text).Count != 1) throw new Exception(what + ": expected exactly one.");
		return r.Replace(text, replacement, 1);
	}

	private static int RunProcess(string file, string arguments, string dir, bool show)
	{
		ProcessStartInfo p = new ProcessStartInfo(file, arguments) { WorkingDirectory = dir, UseShellExecute = false };
		using (Process pr = Process.Start(p))
		{
			pr.WaitForExit();
			return pr.ExitCode;
		}
	}

	private static string Git(string dir, string arguments)
	{
		try
		{
			ProcessStartInfo p = new ProcessStartInfo("git", arguments)
			{ WorkingDirectory = dir, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
			using (Process pr = Process.Start(p))
			{
				string o = pr.StandardOutput.ReadToEnd();
				pr.WaitForExit();
				return pr.ExitCode == 0 ? o.Trim() : null;
			}
		}
		catch { return null; }
	}
}
