using System.Windows;
using ScreenTranslate.Prototype;
using ScreenTranslate.WindowLab;

internal static class WrapChecks
{
    internal static void Run()
    {
        int checks = 0;
        const string first = "Meet me at the", last = "station before sunset.";
        const string sentence = "Meet me at the station before sunset.";
        var top = new Int32Rect(-390, 405, 180, 22);
        var bottom = new Int32Rect(-438, 439, 276, 22);

        void Check(string a, string b, string? expected, Int32Rect? upper = null, Int32Rect? lower = null)
        {
            var actual = CaptionWrap.Join(new ScreenText(a, upper ?? top), new ScreenText(b, lower ?? bottom));
            if (actual != expected)
                throw new InvalidOperationException($"Wrap '{a}' / '{b}' expected '{expected}', got '{actual}'");
            checks++;
        }

        Check(first, last, sentence);
        Check(first, "bridge before sunrise.", "Meet me at the bridge before sunrise.");
        Check(" We need to leave ", " before the train arrives. ", "We need to leave before the train arrives.");
        Check("夜が明けたら、", "港で会おう。", "夜が明けたら、港で会おう。");
        Check("夜が明けたら", "港で会おう。", "夜が明けたら港で会おう。");
        Check("もうすぐ電車が", "来ます。", "もうすぐ電車が来ます。");
        Check(first, last, sentence, lower: new(-390, 439, 276, 22)); // left aligned
        Check(first, last, sentence, new(300, 120, 360, 44), new(204, 188, 552, 44));
        Check(first, last, null, lower: new(-438, 466, 276, 22)); // separate panels
        Check(first, last, null, lower: new(-438, 419, 276, 22)); // overlapping
        Check(first, last, null, lower: new(-352, 439, 276, 22)); // different speakers
        Check(first, last, null, lower: new(-438, 439, 276, 38)); // different sizes
        Check(first, last, null, bottom, top);
        Check(first, last, null, Int32Rect.Empty);

        foreach (var (a, b) in new (string, string)[]
        {
            ("Wait here.", "before the train arrives."),
            ("Wait here", "stay with me."), ("Save game", "load game"),
            ("Meet me at the", "The last train"), ("The last train", "The last train"),
            ("Alice: Meet me at the", last), (first, "Bob: wait here."),
            ("- Meet me at the", last), (first, "• station before sunset."),
            ("Wait here.", "もうすぐ電車が来ます。"), (first, "港で会おう。"),
            ("夜が明けたら、", last), ("もうすぐ電車が来ます。", "ここで少し休もう。"),
            ("待って", "ここで休もう。"), ("駅員：夜が明けたら、", "港で会おう。"),
            ("夜が明けたら、", "「港で会おう。」"), ("夜が明けたら、", "港口集合"),
            ("Meet me at the", "station at 7."), ("Use Ctrl+S to", "save your game."),
            ("Open example.com in", "your browser."), ("Enter your pin", "to continue."),
            ("Type your password to", "continue playing."), ("return to", "mainMenu()"),
            ("Wait for the", "train\nat the station."), ("", last), (first, ""),
            (first, new string('a', 160))
        }) Check(a, b, null);

        Console.WriteLine($"PASS {checks} wrapped-caption checks");
    }
}
