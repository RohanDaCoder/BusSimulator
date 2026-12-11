using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace BusSimulator.Tests;

/// <summary>
/// Parse-every-script: every .cs in the project must load as a script
/// resource the engine can see — the C# twin of the GDScript parse gate.
/// The compile itself (the old def-instead-of-func class of bugs, unknown
/// statics) is the dotnet build's job; this catches broken script paths
/// and files the engine cannot load, and the suites that follow
/// instantiate the node scripts for real (the CI gate's first line of
/// defense).
/// </summary>
public sealed partial class TestParseAll : TestCase
{
    public override Task RunAsync()
    {
        GD.Print("=== parse: every script in the project ===");
        List<string> scripts = AllScripts();
        Check($"found project scripts ({scripts.Count})", scripts.Count >= 16);
        foreach (string path in scripts)
        {
            CSharpScript? s = GD.Load<CSharpScript>(path);
            Check($"parse: {path}", s != null);
        }
        return Task.CompletedTask;
    }

    private static List<string> AllScripts()
    {
        List<string> result = new();
        Stack<string> stack = new();
        stack.Push("res://");
        while (stack.Count != 0)
        {
            string dirPath = stack.Pop();
            using DirAccess? dir = DirAccess.Open(dirPath);
            if (dir == null)
                continue;
            dir.ListDirBegin();
            string f = dir.GetNext();
            while (f != "")
            {
                string full = dirPath.PathJoin(f);
                if (dir.CurrentIsDir())
                {
                    if (!f.StartsWith("."))
                        stack.Push(full);
                }
                else if (f.EndsWith(".cs"))
                    result.Add(full);
                f = dir.GetNext();
            }
            dir.ListDirEnd();
        }
        return result;
    }
}
