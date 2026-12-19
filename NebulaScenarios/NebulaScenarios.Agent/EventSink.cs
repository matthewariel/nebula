#region

using System;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json;

#endregion

namespace NebulaScenarios.Agent;

// Writes the event stream to a file, for a server-mode agent that nobody reads over a socket: every 2 s the new
// events as JSON lines (the fields TakeEvents gives), and every 10 s one line of frame statistics
// ({"frame_stats": ...} with the GetFrameStats fields). Its own thread; the file stays readable while it grows.
public sealed class EventSink : IDisposable
{
    private const int FlushMs = 2000;
    private const int StatsEvery = 5;

    private readonly Thread thread;
    private readonly ManualResetEvent stop = new(false);
    private long afterSeq;

    public EventSink(string path)
    {
        Path = path;
        thread = new Thread(Run) { IsBackground = true, Name = "scenario-event-sink" };
        thread.Start();
    }

    public string Path { get; }

    public void Dispose()
    {
        stop.Set();
        thread.Join(5000);
    }

    private void Run()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path) ?? ".");
            using var stream = new FileStream(Path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            var round = 0;
            var stopping = false;
            while (!stopping)
            {
                stopping = stop.WaitOne(FlushMs);
                while (true)
                {
                    var batch = Events.Take(afterSeq, 4096);
                    if (batch.Dropped > 0)
                    {
                        writer.WriteLine($"{{\"dropped\":{batch.Dropped},\"after_seq\":{afterSeq}}}");
                    }
                    foreach (var ev in batch.Events)
                    {
                        writer.WriteLine(JsonConvert.SerializeObject(ev));
                    }
                    afterSeq = batch.NextSeq;
                    if (batch.Events.Count < 4096)
                    {
                        break;
                    }
                }
                if (++round % StatsEvery == 0 || stopping)
                {
                    writer.WriteLine(JsonConvert.SerializeObject(new { frame_stats = FrameStatsCounter.Read() }));
                }
                writer.Flush();
            }
        }
        catch (Exception ex)
        {
            ScenarioAgent.Log.LogWarning($"Event file {Path} stopped: {ex.Message}");
        }
    }
}
