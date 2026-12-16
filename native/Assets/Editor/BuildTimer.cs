// Per-step timing of the batch builds: `using (BuildTimer.Step("name")) { ... }` logs "[NativeBuild][time] name: 12.3 s" when the block ends
// (also when it throws). tools/native_build.ps1 prints these lines after each Unity step.
using System;
using System.Diagnostics;
using System.Globalization;

public static class BuildTimer
{
    public static IDisposable Step(string name) => new Timing(name);

    sealed class Timing : IDisposable
    {
        readonly string name;
        readonly Stopwatch watch = Stopwatch.StartNew();
        public Timing(string name) { this.name = name; }
        public void Dispose()
        {
            watch.Stop();
            UnityEngine.Debug.Log("[NativeBuild][time] " + name + ": " + watch.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s");
        }
    }
}
