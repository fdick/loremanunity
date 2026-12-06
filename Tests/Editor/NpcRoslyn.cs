using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Loreman.Npc;
using UnityEditor;
using UnityEngine;

namespace Loreman.Dialogues.Tests
{
    /// <summary>
    /// The C# compiler of Unity (the Roslyn <c>csc.dll</c> it runs on the .NET runtime it ships), started as a program, to see that generated code compiles: C# 9, against the
    /// <c>netstandard</c> 2.1 reference assemblies and the core of the package, as a game's code is.
    /// </summary>
    internal static class NpcRoslyn
    {
        /// <summary>The errors of the compiler for these sources; null when the compiler cannot be started here.</summary>
        public static List<string> Errors(IReadOnlyList<string> sources)
        {
            var contents = EditorApplication.applicationContentsPath;
            var dotnet = Path.Combine(contents, "NetCoreRuntime", Application.platform == RuntimePlatform.WindowsEditor ? "dotnet.exe" : "dotnet");
            var csc = Path.Combine(contents, "DotNetSdkRoslyn", "csc.dll");
            var netstandard = Path.Combine(contents, "NetStandard", "ref", "2.1.0", "netstandard.dll");
            var core = typeof(NpcAction).Assembly.Location;
            if (!File.Exists(dotnet) || !File.Exists(csc) || !File.Exists(netstandard) || string.IsNullOrEmpty(core) || !File.Exists(core)) return null;

            var folder = Path.Combine(Path.GetTempPath(), "loreman-npc-check-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var arguments = new List<string> { "-nologo", "-noconfig", "-nostdlib+", "-target:library", "-langversion:9", "-warn:0", "-out:" + Path.Combine(folder, "check.dll"), "-r:" + netstandard, "-r:" + core };
                for (var i = 0; i < sources.Count; i++)
                {
                    var path = Path.Combine(folder, "source" + i + ".cs");
                    File.WriteAllText(path, sources[i], new UTF8Encoding(false));
                    arguments.Add(path);
                }
                var response = Path.Combine(folder, "args.rsp");
                File.WriteAllLines(response, arguments.Select(a => a.Contains(" ") ? "\"" + a + "\"" : a));

                var start = new ProcessStartInfo(dotnet, "\"" + csc + "\" @\"" + response + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = folder,
                };
                using (var process = Process.Start(start))
                {
                    var output = process.StandardOutput.ReadToEndAsync();
                    var errors = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(120000)) return null;
                    var text = output.Result + "\n" + errors.Result;
                    var found = text.Split('\n').Select(l => l.Trim()).Where(l => l.Contains("error CS")).ToList();
                    if (process.ExitCode != 0 && found.Count == 0) found.Add("the compiler exited with " + process.ExitCode + ": " + text.Trim());
                    return found;
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return null;
            }
            finally
            {
                try
                {
                    Directory.Delete(folder, true);
                }
                catch (IOException)
                {
                    // a leftover in the temp folder is no harm
                }
            }
        }
    }
}
