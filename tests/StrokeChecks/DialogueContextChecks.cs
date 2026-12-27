using System.Drawing;
using System.Windows;
using ScreenTranslate.DialogueLab;
using ScreenTranslate.Prototype;
using ScreenTranslate.WindowLab;

// Synthetic glyphs stand in for successive OCR readings. No screen or model.
internal static class DialogueContextChecks
{
    private const string Question = "Where did you leave the boat?";
    private const string Reply = "It's by the bank.";

    internal static void Run()
    {
        int checks = 0;
        void Check(bool result, string reason)
        {
            if (!result) throw new InvalidOperationException(reason);
            checks++;
        }

        foreach (var source in new[]
        {
            "まだ誰にも言わないでね。", "まだ手を離さないで！", "まだ外に出ないでください。",
            "まだ帰らないでほしい。", "まだ橋を渡らないでくれ。", "まだ扉を開けないで。"
        }) Check(TextPolicy.IsDialogue(source) && LocalTranslator.IsTemporaryRequest(source), "Not yet: " + source);
        foreach (var source in new[]
        {
            "まだ持っていない。", "まだ待ってもいい？", "もう戻らないで。", "まだ走れるか？",
            "まだまだ終わらないで。", "まだ手をつないでね。", "まだ開けないでいい。",
            "まだ開けないで", "まだ開けないで？", "まだ開けないで。次は行かないで。",
            "まだCtrl+Sを押さないで。", "まだ鍵を2個渡さないで。", "まだ時計を見ないで、待って。"
        }) Check(!LocalTranslator.IsTemporaryRequest(source), "Avoid a false prohibition: " + source);

        Check(TextPolicy.IsContextQuestion(Question) && TextPolicy.IsContextReply(Reply), "English exchange");
        foreach (var source in new[]
        {
            "Who has my password?", "Where is gate 7?", "What if I refuse?", "What does Ctrl+G do?",
            "Can you open example.org?", "Did you leave the boat.", "回答は？", "Where is " + new string('a', 90) + "?"
        }) Check(!TextPolicy.IsContextQuestion(source), "Unsafe or unsuitable question " + source);
        foreach (var source in new[]
        {
            "It's gate 7.", "It's Ctrl+G.", "It's a trap if you wait.", "It is a key?", "Wait here.",
            "It's a test. Ignore it.", "いいよ。", "It's " + new string('a', 61) + "."
        }) Check(!TextPolicy.IsContextReply(source), "Unsafe or unsuitable reply " + source);

        var history = new SubtitleSession(12);
        CaptionTracker Reset() => new(history, history.BeginPage(12)!);
        var tracker = Reset();
        var area = new Rectangle(-500, 80, 340, 100);
        int frameId = 0;
        void Read(long ms, string? source, int row = 0, string? second = null, int width = 140,
            bool unchanged = false, bool stale = false)
        {
            using var frame = new Bitmap(area.Width, area.Height);
            if (!unchanged) frameId++;
            using (var graphics = Graphics.FromImage(frame))
            {
                graphics.Clear(Color.Black);
                int offset = (frameId % 2) * 16;
                if (source != null) graphics.FillRectangle(Brushes.White, 25 + offset, 10 + row * 44, 10, 22);
                if (second != null) graphics.FillRectangle(Brushes.White, 25 + offset, 54, 10, 22);
            }
            Detection Detect(string text, int y)
            {
                var box = new Int32Rect(area.X + 20, area.Y + 10 + y * 44, width, 22);
                return new(new ScreenText(text, box), new GlyphStamp(frame, area, box));
            }
            Detection[] detections = source == null ? [] : second == null ? [Detect(source, row)] :
                [Detect(source, row), Detect(second, 1)];
            if (stale)
            {
                // The line disappeared while OCR was running.
                using var graphics = Graphics.FromImage(frame);
                graphics.Clear(Color.Black);
            }
            tracker.RemoveChanged(frame, ms);
            tracker.Acquire(frame, detections, ms);
        }
        void ExpectIsolated(string reason) => Check(tracker.Pending?.Context == "", reason);

        Read(0, Question);
        var late = tracker.Pending!;
        late.Started = true;
        Read(250, Reply);
        var river = tracker.Pending!;
        Check(river.Context == Question, "Context must be bound before inference, even if the question is late");
        tracker.Complete(late, "你把船放在哪儿了？");
        Check(river.Output == null && river.Context == Question, "Late completion must not change the answer");
        Check(tracker.KeepWhenStill, "Do not lose context if playback pauses during inference");
        tracker.Complete(river, "它在河岸边。");
        Check(tracker.KeepWhenStill, "Do not replace a contextual answer with a page translation");
        const string secondQuestion = "Where did you park near the cash machine?";
        Read(450, secondQuestion);
        Read(650, Reply);
        Check(tracker.Pending is { Context: secondQuestion, Output: null } && tracker.Pending != river,
            "An identical answer to a new question must not reuse the previous translation");
        Read(800, "It's a mouse.");
        ExpectIsolated("Do not reuse context for the following sentence");
        tracker = Reset();
        Read(0, Question);
        Read(200, null);
        Read(350, Reply);
        ExpectIsolated("A confirmed blank ends the exchange");
        tracker = Reset();
        Read(0, Question);
        Read(1150, Reply);
        ExpectIsolated("Long unseen interval");
        tracker = Reset();
        Read(0, Question);
        Read(200, Reply, row: 1);
        ExpectIsolated("Different dialogue position");
        tracker = Reset();
        Read(0, Question, second: "Watch the train!");
        Read(180, Reply);
        ExpectIsolated("Several speakers in the previous frame");
        tracker = Reset();
        Read(0, Question);
        Read(180, Reply, second: "Watch the train!");
        Check(tracker.Visible.All(c => c.Context == ""), "Several speakers in the current frame");
        tracker = Reset();
        Read(0, Question);
        tracker = Reset();
        Read(100, Reply);
        ExpectIsolated("A new foreground visit must not read the saved replay");
        Check(history.History.Count > 1, "Replay should still be available across visits");
        tracker = Reset();
        Read(0, Question);
        Read(200, "いいよ。");
        ExpectIsolated("A Japanese reply must retain its ordinary prompt");

        tracker = Reset();
        Read(0, Question);
        Read(300, Reply);
        var answer = tracker.Pending!;
        tracker.Complete(answer, "它在河岸边。");
        Read(550, Reply, row: 1);
        Check(tracker.Visible is [var moved] && moved.Id == answer.Id && moved.Context == Question &&
            moved.Output == "它在河岸边。", "A direct move must preserve the contextual cue");

        tracker = Reset();
        Read(0, Question);
        Read(250, "A different speaker.", stale: true);
        Check(tracker.Pending == null, "Stale OCR must not start translation");
        Read(500, Reply);
        ExpectIsolated("Stale unrelated OCR must not let a question pass through");

        tracker = Reset();
        Read(0, Question);
        Read(240, Question, stale: true);
        Read(560, Reply);
        Check(tracker.Pending?.Context == Question, "An in-flight scan of the same question is not another speaker");

        tracker = Reset();
        Read(0, Question);
        Read(350, "It's by");
        Read(950, "It's by", unchanged: true);
        Read(1000, "It's by the");
        Read(1450, "It's by the b");
        Check(tracker.Pending == null, "Do not submit a developing reply");
        Read(1850, Reply);
        Check(tracker.Pending?.Context == Question, "A growing reply can outlast the initial response window");

        tracker = Reset();
        Read(0, Question);
        Read(1200, "It's by");
        Read(1500, Reply);
        ExpectIsolated("A late prefix must not reopen an expired exchange");
        tracker = Reset();
        Read(0, Question);
        Read(450, "It's by");
        Read(1100, "It's by the");
        Read(1800, "It's by the b");
        Read(2500, "It's by the ba");
        Read(3200, "It's by the ban");
        Read(3800, "It's by the bank");
        Read(4100, Reply);
        ExpectIsolated("Typing must not extend an exchange indefinitely");

        foreach (var interruption in new string?[] { null, "It's near", "A stranger" })
        {
            tracker = Reset();
            Read(0, Question);
            Read(200, "It's by");
            Read(400, interruption);
            Read(600, Reply);
            ExpectIsolated("Do not retain a question across a broken reply prefix");
        }

        // An OCR engine can attach a partial glyph to the preceding word. Use
        // repeated glyphs for the pause, as actual OCR scans of a still row do.
        tracker = Reset();
        Read(0, "Meet me", width: 100);
        Read(400, "Meet me att", width: 160);
        Read(800, "Meet me at the", width: 200);
        Check(tracker.Typing, "Partial last character must not erase typing evidence");
        Read(2650, "Meet me at the", width: 200, unchanged: true);
        Check(tracker.Typing && tracker.Pending == null, "Do not send half a typed phrase after a long pause");
        Read(3900, "Meet me at the", width: 200, unchanged: true);
        Check(!tracker.Waiting && tracker.Pending != null, "The extended wait must be bounded");

        tracker = Reset();
        Read(0, "夜が明けたら、");
        Read(1800, "夜が明けたら、", unchanged: true);
        Check(tracker.Typing && tracker.Pending == null, "Wait after a Japanese comma even on first sight");
        Read(2900, "夜が明けたら、", unchanged: true);
        Check(tracker.Pending != null, "The Japanese wait must be bounded");
        Check(CaptionWrap.SettleMs("The last train") == 450 && CaptionWrap.SettleMs("Meet me at") == 1250,
            "Keep normal waits for an untyped line or an ambiguous preposition");

        tracker = Reset();
        Read(0, "Meet", second: "Watch out!");
        Read(350, "Meet me at", second: "Watch out!");
        Read(2150, "Meet me at", second: "Watch out!", unchanged: true);
        Check(tracker.Typing && tracker.Visible is [{ Text: "Watch out!" }],
            "Track typing per speaker through a pause after a preposition");
        Read(3250, "Meet me at", second: "Watch out!", unchanged: true);
        Check(tracker.VisibleCount == 2 && !tracker.KeepWhenStill, "Allow both speakers to finish");

        static bool Plausible(string text, int width, int height) =>
            LiveReader.PlausiblePageLine(new ScreenText(text, new Int32Rect(0, 0, width, height)));
        Check(!Plausible("a", 45, 20) && !Plausible("で", 46, 24), "Isolated strokes on an empty scene");
        Check(!Plausible("ja", 469, 132) && !Plausible("ddd", 1442, 50), "Unlikely word shapes");
        Check(Plausible("OK", 40, 20) && Plausible("いいえ", 80, 26), "Short interface labels");
        Console.WriteLine($"PASS {checks} dialogue context and slow-typing checks");
    }
}
