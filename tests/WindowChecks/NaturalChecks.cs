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

    // Unseen during prompt drafting. Keep this order aligned with U01–U20
    // in the review so changes in wording can be inspected separately.
    private static readonly string[] Requests =
    [
        "まだその箱を開けないでね。", "まだドアを閉めないで。",
        "まだ出発しないでください。", "まだここから離れないでくれ。",
        "まだ何も食べないで。", "まだその道具を使わないで。",
        "まだ地図を捨てないで！", "まだこの部屋に入らないでね。",
        "まだゲームを終了しないでください。", "まだ私の名前を呼ばないで。",
        "まだ彼に答えを教えないで。", "まだその金を払わないでくれ。",
        "まだ走り出さないで。", "まだロープを切らないで！",
        "まだ電気を消さないでほしい。", "まだこの村を出ないで。",
        "まだ宝石を売らないでください。", "まだ彼女を起こさないでね。",
        "まだ鍵を渡さないで。", "まだ助けを呼ばないでくれ。"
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
            var chosen = !TextPolicy.IsDialogue(source) ? "neutral" :
                LocalTranslator.IsTemporaryRequest(source) ? "temporary" : "dialogue";
            Console.WriteLine($"{i + 1:D2} | {source} | {pair[0]} | {pair[1]} | {times[0]} | {times[1]} | {chosen}");
        }
        Console.WriteLine($"PASS {Lines.Length} guarded pairs. Review meaning and tone separately.");
        int markers = 0;
        for (int i = 0; i < Requests.Length; i++)
        {
            string source = Requests[i];
            if (!TextPolicy.IsDialogue(source) || !LocalTranslator.IsTemporaryRequest(source))
                throw new Exception($"Unexpected prompt for U{i + 1:D2}.");
            var raw = await model.TranslateAsync(source, "", default, dialogue: true);
            var text = TextPolicy.Guard(source, raw) ?? throw new Exception($"Rejected U{i + 1:D2}.");
            if (text.Contains("先别") || text.Contains("先不要") || text.Contains("暂时") || text.Contains("还不要"))
                markers++;
            Console.WriteLine($"U{i + 1:D2} | {source} | {text}");
        }
        Console.WriteLine($"PASS {Requests.Length} guarded requests. Found time markers in {markers}. Review actions separately.");
        return 0;
    }
}
