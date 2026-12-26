using System.Diagnostics;
using ScreenTranslate.DialogueLab;
using ScreenTranslate.WindowLab;

// Only synthetic text. The output guard checks structure, not meaning or voice.
internal static class NaturalChecks
{
    private static readonly string[] Lines =
    [
        "Meet me at the station before sunset.", "Meet me at the station.",
        "We need to leave now.", "You didn't have to do that.",
        "You know what? Forget it.", "Wait here.",
        "Don't look back, no matter what.", "Are you serious?",
        "ここで少し休もう。", "夜が明けたら、港で会おう。",
        "もうすぐ電車が来ます。", "別に、待ってたわけじゃないけど。",
        "えっ、もう行くの？", "無理しなくていいよ。",
        "そんなつもりじゃなかったんだ。", "ほら、やればできるじゃん。",
        "You made it!", "Could you give me a hand?",
        "先に行って。すぐ追いつくから。", "まだ誰にも言わないでね。",
        "まさか、本当に来てくれるなんて。",
        // Additional lines held back during prompt selection.
        "Hurry up, we're running out of time!", "I'd rather go alone.",
        "Promise me you'll come back.", "Just one more minute, please.",
        "気をつけて帰ってね。", "ちょっと待ってよ。",
        "やっぱり、やめておく。", "そんなに急がなくてもいいのに。"
    ];

    internal static async Task<int> RunAsync()
    {
        string[] neutral =
        [
            "Start game", "Press Ctrl+S to save.", "Open config.yaml.",
            "Visit https://example.com/help.", "We have 10 seconds!", "パスワードを入力してください。",
            "Don't open the gate until I get back.", "I'm not leaving without her.",
            "雨がやむまで、ここで待とう。", "Wait here.", "Don't look back, no matter what.",
            "Do not enter the house.", "Never turn back!", "Run!"
        ];
        if (neutral.Any(TextPolicy.IsDialogue) || !Lines.Except(neutral).All(TextPolicy.IsDialogue))
            throw new Exception("Unexpected dialogue prompt selection.");

        using var model = new LocalTranslator();
        await model.WarmAsync(default);
        var times = new long[2];
        var pair = new string[2];
        for (int i = 0; i < Lines.Length; i++)
        {
            string source = Lines[i];
            // Alternate order so the same mode does not always run first.
            for (int j = 0; j < 2; j++)
            {
                int mode = (i + j) % 2;
                var clock = Stopwatch.StartNew();
                string result = await model.TranslateAsync(source, "", default, dialogue: mode == 1);
                times[mode] = clock.ElapsedMilliseconds;
                pair[mode] = TextPolicy.Guard(source, result)
                    ?? throw new Exception($"Output rejected for line {i + 1}, mode {mode}.");
            }
            var chosen = TextPolicy.IsDialogue(source) ? "dialogue" : "neutral";
            Console.WriteLine($"{i + 1:D2} | {source} | {pair[0]} | {pair[1]} | {times[0]} | {times[1]} | {chosen}");
        }
        Console.WriteLine($"PASS {Lines.Length} guarded pairs. Review meaning and tone separately.");
        return 0;
    }
}
