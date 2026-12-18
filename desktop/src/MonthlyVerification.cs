using System.IO;
using System.Linq;

namespace Duet;

internal static partial class Verification
{
    // Exercise the production scheduler and real Office workers against fresh
    // bundled copies. No screen recording, microphone, network or model needed.
    static async Task VerifyMonthly(string report, Action<object> record)
    {
        string folder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(report)!,
            "sample-" + Guid.NewGuid().ToString("N"))).FullName;
        Desktop.ExtractExample(folder);
        using var desk = await OfficeDesk.Project(folder, studio:false, sample:true, showWindows:false);
        using var session = new Duplex(desk, await desk.Observe(default)) { AllowModel = false, Pace = 100 };
        string Pick(string en, string zh) => I18n.IsEnglish ? en : zh;
        async Task Run(string command)
        {
            await session.Submit(command).WaitAsync(TimeSpan.FromSeconds(60));
            Require(!session.State.Running && session.State.Completed > 0, command+" · "+session.State.Status);
        }
        await Run(Pick("Open the income statement", "打开收支明细"));
        Require(desk.Kind == "excel", "Excel");
        var firstRow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Row(string role, string message)
        {
            if (role == "回读" && session.State.Completed == 2 && !firstRow.Task.IsCompleted)
            {
                session.SpeechStart();
                firstRow.TrySetResult();
            }
        }
        session.Message += Row;
        var all = session.Submit(Pick("Calculate the profit for each month", "帮我算一下每个月的利润"));
        await firstRow.Task.WaitAsync(TimeSpan.FromSeconds(30));
        session.Message -= Row;
        await session.Submit(Pick("Hold on a second.", "等一下"), true);
        await session.Submit(Pick("Status", "进度"));
        await Task.Delay(350);
        Require(session.State.Paused && session.State.Completed == 2, "Pause");
        await Run(Pick("Only calculate May’s profit.", "只算五月的利润"));
        await all.WaitAsync(TimeSpan.FromSeconds(10));
        var sheet = session.State.Scene;
        string? Cell(string name) => sheet.Items.Single(x=>x.Name==name).Text;
        Require(Cell("D3") == Pick("400000","40") && Cell("D7") == Pick("700000","70"), "D3, D7");
        Require(new[]{"D4","E4","D5","E5","D6","E6","D8","E8"}.All(n=>string.IsNullOrEmpty(Cell(n))), "Unexpected cell change");
        await Run(Pick("Add the May numbers to the deck.", "把五月的结果写进简报"));
        Require(desk.Kind=="ppt", "PowerPoint");
        var growth = I18n.T("Logic.GrowthShape");
        Element Growth() => session.State.Scene.Items.Single(x=>x.Name==growth);
        Require(Growth().Text?.Contains("12.5")==true, growth);
        var original = Growth().Size;
        await Run(Pick("Make the growth rate bigger.", "把涨幅放大一点"));
        Require(Growth().Size > original, "Font size");
        record(new { locale=I18n.Locale, verifiedBeforePause=2, mayProfit=Cell("D7"),
            growth=Growth().Text, fontSize=Growth().Size });
    }
}
