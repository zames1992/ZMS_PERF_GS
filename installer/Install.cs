using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ZmsSetup
{
    public sealed class ModelList { public Artifact[] files { get; set; } }
    public sealed class RuntimeList { public int schema { get; set; } public Artifact[] artifacts { get; set; } }

    internal static class Install
    {
        private static readonly string[] Helpers = {
            "Install-Runtime.ps1", "install_runtime.py", "runtime-lock.json", "sitecustomize.py",
            "Ensure-Prerequisites.ps1"
        };

        private static Stream Resource(string name)
        {
            Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("zms." + name);
            if (stream == null) throw new InvalidDataException("Setup is missing " + name);
            return stream;
        }

        private static T ReadJson<T>(string resource)
        {
            using (var stream = Resource(resource))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                return new JavaScriptSerializer().Deserialize<T>(reader.ReadToEnd());
        }

        private static void SaveResource(string name, string dest)
        {
            using (var stream = Resource(name))
            using (var output = new FileStream(dest, FileMode.CreateNew))
                stream.CopyTo(output);
        }

        private static string Inside(string root, string relative)
        {
            string[] parts = relative.Replace('\\', '/').TrimEnd('/').Split('/');
            if (parts.Any(p => String.IsNullOrEmpty(p) || p == "." || p == ".." ||
                p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || p.EndsWith(".") || p.EndsWith(" ")))
                throw new InvalidDataException("Invalid embedded path: " + relative);
            string path = Path.GetFullPath(Path.Combine(root, String.Join(Path.DirectorySeparatorChar.ToString(), parts)));
            if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid embedded path.");
            return path;
        }

        private static void ExtractApp(string stage)
        {
            using (var stream = Resource("app.zip"))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                foreach (var entry in zip.Entries)
                {
                    string path = Inside(stage, entry.FullName);
                    if (entry.Name.Length == 0) { Directory.CreateDirectory(path); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    // The runtime and application share four upstream license notices.
                    bool antlr = entry.FullName == "runtime/inference/Lib/site-packages/antlr4_python3_runtime-4.9.3.dist-info/LICENSE.txt";
                    if (!antlr && File.Exists(path))
                    {
                        using (var existing = File.OpenRead(path))
                        using (var expected = entry.Open())
                        using (var hash = SHA256.Create())
                            if (existing.Length != entry.Length || !hash.ComputeHash(existing).SequenceEqual(hash.ComputeHash(expected)))
                                throw new InvalidDataException("Conflicting packaged files: " + entry.FullName);
                        continue;
                    }
                    using (var input = entry.Open())
                    using (var output = new FileStream(path, antlr ? FileMode.Create : FileMode.CreateNew))
                        input.CopyTo(output);
                }
            }
        }

        private static void CleanDirectory(string path)
        {
            var directory = new DirectoryInfo(path);
            if (!directory.Exists) return;
            if ((directory.Attributes & FileAttributes.ReparsePoint) == 0)
            {
                foreach (var item in directory.GetFileSystemInfos())
                {
                    if ((item.Attributes & FileAttributes.Directory) != 0) CleanDirectory(item.FullName);
                    else
                    {
                        if ((item.Attributes & FileAttributes.ReadOnly) != 0 &&
                            (item.Attributes & FileAttributes.ReparsePoint) == 0)
                            item.Attributes &= ~FileAttributes.ReadOnly;
                        item.Delete();
                    }
                }
            }
            directory.Delete();
        }

        private static void BestEffort(Action cleanup)
        {
            try { cleanup(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void RunHelper(string script, string working, string args, Action<string> message)
        {
            string powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            var start = new ProcessStartInfo(powershell,
                "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File \"" + script + "\" " + args);
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            start.WorkingDirectory = working;
            var error = new StringBuilder();
            using (Process proc = new Process { StartInfo = start })
            {
                proc.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                { if (!String.IsNullOrWhiteSpace(e.Data)) message(e.Data); };
                proc.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (String.IsNullOrWhiteSpace(e.Data)) return;
                    if (error.Length > 3000) error.Remove(0, 1500);
                    error.AppendLine(e.Data);
                };
                proc.Start();
                proc.BeginErrorReadLine();
                proc.BeginOutputReadLine();
                proc.WaitForExit();
                if (proc.ExitCode == 3010) throw new IOException("Restart Windows, then open setup again to finish.");
                if (proc.ExitCode == 1223) throw new IOException("The Microsoft runtime installation was cancelled.");
                if (proc.ExitCode != 0)
                    throw new IOException(Path.GetFileName(script) + " could not finish. " + error.ToString().Trim());
            }
        }

        internal static string Destination(string value)
        {
            if (String.IsNullOrWhiteSpace(value) || !Path.IsPathRooted(value) ||
                value.Length < 3 || value[1] != ':' || value[2] != '\\')
                throw new IOException("Choose an absolute folder on a local drive, such as D:\\ZMS_PERF_GS.");
            string dest = Path.GetFullPath(value).TrimEnd(Path.DirectorySeparatorChar);
            if (Directory.GetParent(dest + "\\") == null || Path.GetPathRoot(dest + "\\").TrimEnd('\\') == dest ||
                Path.GetFileName(dest).StartsWith(".zms", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose an application folder on a local drive.");
            if (File.Exists(dest) || (Directory.Exists(dest) &&
                ((File.GetAttributes(dest) & FileAttributes.ReparsePoint) != 0 || Directory.EnumerateFileSystemEntries(dest).Any())))
                throw new IOException("This location is in use. Choose a new or empty folder.");
            return dest;
        }

        internal static void Run(string dest, Action<string> message, Action<int> progress,
                                 Action<bool> canCancel, CancellationToken token)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Artifact[] models = ReadJson<ModelList>("models.json").files;
            RuntimeList runtime = ReadJson<RuntimeList>("runtime-lock.json");
            if (runtime.schema != 1 || runtime.artifacts == null || runtime.artifacts.Length == 0 ||
                models == null || models.Length != 6) throw new InvalidDataException("Incomplete setup manifest.");
            foreach (var model in models) model.file = "model-" + model.sha256 + ".bin";
            Artifact[] items = runtime.artifacts.Concat(models).ToArray();
            foreach (var item in items) Downloads.Validate(item);
            if (items.Select(i => i.file).Distinct(StringComparer.OrdinalIgnoreCase).Count() != items.Length)
                throw new InvalidDataException("Duplicate download filename.");
            long total = items.Sum(i => i.size), completed = 0;
            string parent = Path.GetDirectoryName(dest);
            Directory.CreateDirectory(parent);
            string cache = Path.Combine(parent, ".ZMS_PERF_GS-setup-cache");
            Directory.CreateDirectory(cache);
            if ((File.GetAttributes(cache) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("The setup cache must be a regular directory.");
            string lockFile = Path.Combine(cache, ".install.lock");
            Downloads.CheckCachePath(lockFile);
            FileStream guard;
            try { guard = new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { throw new IOException("The setup cache is in use. Close the other setup window and retry."); }
            using (guard)
            {
                string id = Guid.NewGuid().ToString("N").Substring(0, 12);
                string stage = Path.Combine(parent, ".zms-" + id);
                string work = Path.Combine(parent, ".zms-tools-" + id);
                if (Directory.Exists(stage) || Directory.Exists(work))
                    throw new IOException("The temporary location is in use. Open setup again.");
                using (var app = Resource("app.zip"))
                using (var entries = new ZipArchive(app, ZipArchiveMode.Read))
                {
                    int longest = entries.Entries.Max(e => e.FullName.Length);
                    if (Math.Max(stage.Length, dest.Length) + 1 + longest >= 260)
                        throw new IOException("Choose a shorter installation path, such as D:\\ZMS_PERF_GS.");
                }
                long cached = items.Sum(i =>
                {
                    var complete = new FileInfo(Path.Combine(cache, i.file));
                    var part = new FileInfo(complete.FullName + ".part");
                    return complete.Exists && complete.Length == i.size ? i.size :
                        (part.Exists && part.Length <= i.size ? part.Length : 0L);
                });
                long requiredSpace = 13000000000L + total - cached;
                if (new DriveInfo(Path.GetPathRoot(dest)).AvailableFreeSpace < requiredSpace)
                    throw new IOException("Setup needs approximately " + Math.Ceiling(requiredSpace / 1e9) +
                        " GB free on this drive. Free up space or choose another folder.");
                try
                {
                    Directory.CreateDirectory(stage);
                    Directory.CreateDirectory(work);
                    foreach (string helper in Helpers) SaveResource(helper, Path.Combine(work, helper));
                    message("Checking the Microsoft Visual C++ runtime...");
                    canCancel(false);
                    RunHelper(Path.Combine(work, "Ensure-Prerequisites.ps1"), work, "", message);
                    canCancel(true);
                    var timer = Stopwatch.StartNew();
                    foreach (var item in items)
                    {
                        token.ThrowIfCancellationRequested();
                        Downloads.Fetch(item, cache, delegate(long current)
                        {
                            if (timer.ElapsedMilliseconds >= 150 || current == item.size)
                            {
                                progress((int)((completed + current) * 1000L / total));
                                timer.Restart();
                            }
                        }, message, token);
                        completed += item.size;
                    }
                    token.ThrowIfCancellationRequested();
                    canCancel(false);
                    message("Preparing Python, CUDA libraries and the viewer...");
                    RunHelper(Path.Combine(work, "Install-Runtime.ps1"), work,
                        "-Stage \"" + stage + "\" -Cache \"" + cache + "\"", message);
                    message("Unpacking the application...");
                    ExtractApp(stage);
                    SaveResource("guide.pdf", Path.Combine(stage, "User Guide.pdf"));
                    foreach (var model in models)
                    {
                        message("Adding " + model.path);
                        string destFile = Inside(stage, model.path);
                        Directory.CreateDirectory(Path.GetDirectoryName(destFile));
                        File.Copy(Path.Combine(cache, model.file), destFile);
                    }
                    Directory.CreateDirectory(Path.Combine(stage, "Scenes"));
                    foreach (string required in new[] { "ZMS_PERF_GS.exe", "runtime/inference/python.exe",
                        "runtime/viewer/python.exe", "app/gpu_profiles.json", "User Guide.pdf" })
                        if (new FileInfo(Inside(stage, required)).Length == 0)
                            throw new InvalidDataException("Missing application file: " + required);
                    token.ThrowIfCancellationRequested();
                    Destination(dest);
                    if (Directory.Exists(dest)) Directory.Delete(dest, false);
                    Directory.Move(stage, dest);
                    message("Finishing...");
                    foreach (var item in items) BestEffort(() => File.Delete(Path.Combine(cache, item.file)));
                }
                finally
                {
                    BestEffort(() => CleanDirectory(work));
                    BestEffort(() => CleanDirectory(stage));
                }
            }
            BestEffort(() => File.Delete(lockFile));
            BestEffort(() => Directory.Delete(cache, false));
        }
    }
}
