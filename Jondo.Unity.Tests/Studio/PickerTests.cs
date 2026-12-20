using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Ui;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Studio;

public sealed class PickerTests(ITestOutputHelper output)
{
    [AvaloniaFact]
    public void Searching_thousands_of_NPCs_reuses_labels_and_does_not_draw_portraits()
    {
        var npcs = Enumerable.Range(1, 6500).Select(id => new NpcSummary
        {
            Id = id,
            Name = id <= 100 ? $"Lorkos {id}" : $"Other NPC {id}",
        }).ToArray();
        int labels = 0, portraits = 0;
        var picker = Picker.Of(npcs, npc => { labels++; return npc.Name; }, npc => npc.Id,
            "NPC", _ => { }, loadPicture: (_, _) => { portraits++; return Task.FromResult<IImage?>(null); });
        var watch = Stopwatch.StartNew();
        var matches = npcs.Where(npc => picker.ItemFilter!("lo", npc)).ToArray();
        Assert.Equal(npcs.Take(40), matches);
        Assert.Equal(npcs.Take(40), npcs.Where(npc => picker.ItemFilter!("LORK", npc)));
        Assert.Single(npcs, npc => picker.ItemFilter!("6500", npc));
        watch.Stop();

        output.WriteLine($"Three searches across 6,500 NPCs: {watch.Elapsed.TotalMilliseconds:F1} ms");
        Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(250), $"Search took {watch.Elapsed}");
        Assert.Equal(npcs.Length, labels);
        Assert.Equal(0, portraits);
    }

    [AvaloniaFact]
    public async Task Portrait_loading_does_not_block_the_UI_and_cancels_detached_requests()
    {
        var completion = new TaskCompletionSource<IImage?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var image = new Image();
        CancellationToken token = default;
        Picker.LoadPicture(image, cancellation => { token = cancellation; return completion.Task.WaitAsync(cancellation); });
        var window = new Window { Content = image };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(token.CanBeCanceled);
            Assert.Null(image.Source);
            var picture = new DrawingImage();
            completion.SetResult(picture);
            // The load ends on the thread pool and posts the rest to the UI thread: a fixed 20 ms
            // was not always enough on a machine busy with the rest of the run (Source still null).
            var arrival = Stopwatch.StartNew();
            while (image.Source == null && arrival.Elapsed < TimeSpan.FromSeconds(10))
            {
                await Task.Delay(5);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Same(picture, image.Source);

            var pending = new TaskCompletionSource<IImage?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var replacement = new Image();
            Picker.LoadPicture(replacement, cancellation => { token = cancellation; return pending.Task.WaitAsync(cancellation); });
            window.Content = replacement;
            Dispatcher.UIThread.RunJobs();
            Assert.False(token.IsCancellationRequested);
            window.Content = null;
            Assert.True(token.IsCancellationRequested);
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(replacement.Source);
        }
        finally { window.Close(); }
    }
}
