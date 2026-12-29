// Compiles C# sources into a Windows .exe that targets .NET Framework 4.8
// (built into Windows 10 1903+ and Windows 11), using the Roslyn compiler that
// ships inside PowerShell 7. Embeds an application manifest, an icon and a
// version resource taken from the [Assembly*] attributes in the sources.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

public static class ExeBuilder
{
    public static string[] Build(string[] sources, string outPath, string refDir, string manifestPath, string iconPath, bool windowsApp)
    {
        var parse = new CSharpParseOptions(LanguageVersion.CSharp7_3);
        var trees = sources.Select(s => CSharpSyntaxTree.ParseText(File.ReadAllText(s), parse, s)).ToList();
        // Only the framework assemblies a WinForms tool needs (the folder also holds native DLLs).
        var names = new[] { "mscorlib", "System", "System.Core", "System.Drawing", "System.Windows.Forms", "System.Xml" };  // copies live in exe-build/ref-net48
        var refs = names.Select(n => (MetadataReference)MetadataReference.CreateFromFile(Path.Combine(refDir, n + ".dll"))).ToList();
        var opts = new CSharpCompilationOptions(windowsApp ? OutputKind.WindowsApplication : OutputKind.ConsoleApplication)
            .WithOptimizationLevel(OptimizationLevel.Release)
            .WithPlatform(Platform.AnyCpu)
            .WithDeterministic(true);
        var comp = CSharpCompilation.Create(Path.GetFileNameWithoutExtension(outPath), trees, refs, opts);
        var diags = new List<string>();
        Stream manifest = !string.IsNullOrEmpty(manifestPath) ? File.OpenRead(manifestPath) : null;
        Stream icon = !string.IsNullOrEmpty(iconPath) ? File.OpenRead(iconPath) : null;
        try
        {
            var win32 = comp.CreateDefaultWin32Resources(true, manifest == null, manifest, icon);
            using (var pe = File.Create(outPath))
            {
                EmitResult r = comp.Emit(pe, win32Resources: win32);
                foreach (var d in r.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning))
                    diags.Add(d.ToString());
                if (!r.Success) { diags.Insert(0, "BUILD FAILED"); }
            }
        }
        finally { if (manifest != null) manifest.Dispose(); if (icon != null) icon.Dispose(); }
        if (diags.Count > 0 && diags[0] == "BUILD FAILED") { try { File.Delete(outPath); } catch { } }
        return diags.ToArray();
    }
}
