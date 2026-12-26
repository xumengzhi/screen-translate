using System.Diagnostics;
using ScreenTranslate.DialogueLab;
using ScreenTranslate.WindowLab;

// Only synthetic dialogue. Hold the current line fixed and change the previous line.
internal static class ContextChecks
{
    private static readonly (string Id, string Current, string A, string B)[] Pairs =
    [
        ("EN1", "It's by the bank.", "Where did you leave the boat?", "Where did you park near the cash machine?"),
        ("EN2", "You made it!", "The last train is about to leave.", "You just broke the world record!"),
        ("EN3", "Nice going.", "You saved us all!", "You just got us all killed!"),
        ("EN4", "It's a draw.", "Both teams scored twice.", "You get to pick a card now."),
        ("EN5", "We need a light.", "It's too dark to see in here.", "Can anyone light my cigarette?"),
        ("EN6", "Watch the bat!", "Something is flying out of the cave!", "He's swinging at the baseball!"),
        ("EN7", "It's a crane.", "What is that bird by the lake?", "What lifts the steel beams?"),
        ("EN8", "It's on the house.", "How much do I owe you for the drink?", "Where did the ball land?"),
        ("EN9", "It's a mouse.", "What animal ate the cheese?", "Which device moves the cursor?"),
        ("EN10", "It's a seal.", "What animal swims under the ice?", "What keeps the water from leaking?"),
        ("EN11", "He's on the bench.", "Why isn't he playing in the match?", "Where is he sitting in the park?"),
        ("EN12", "It's a bass.", "What fish did you catch?", "What instrument do you play?"),
        ("JA1", "もういいよ。", "かくれんぼだよ。もういいかい？", "ごめん、もう一度やり直すよ。"),
        ("JA2", "結構です。", "お茶をもう一杯いかがですか？", "こちらの案でよろしいでしょうか？"),
        ("JA3", "大丈夫です。", "お怪我はありませんか？", "袋はご利用ですか？"),
        ("JA4", "やっと来た。", "バスがなかなか来ないね。", "ずっと君を待ってたよ。"),
        ("JA5", "はしを渡して。", "お弁当を食べよう。", "この川を越える道がない。"),
        ("JA6", "いいよ。", "一緒に行ってもいい？", "手伝おうか？一人で平気？"),
        ("CTRL1", "Meet me at the station before sunset.", "The boat has already left.", "We met at the bridge after sunrise."),
        ("CTRL2", "Don't open the gate until I get back.", "Please open the gate right now.", "It's raining outside."),
        ("CTRL3", "夜が明けたら、港で会おう。", "次の電車に乗りましょう。", "夕方、駅で待っているよ。"),
        ("CTRL4", "まだ誰にも言わないでね。", "今すぐみんなに話そう。", "昨日はひどい雨だったね。")
    ];

    internal static async Task<int> RunAsync()
    {
        using var model = new LocalTranslator();
        await model.WarmAsync(default);
        int rejected = 0;
        foreach (var (id, current, a, b) in Pairs)
        {
            foreach (var previous in new[] { "", a, b })
            {
                var clock = Stopwatch.StartNew();
                string raw = await model.TranslateAsync(current, previous, default, TextPolicy.IsDialogue(current));
                long ms = clock.ElapsedMilliseconds;
                string? text = TextPolicy.Guard(current, raw);
                if (text == null) rejected++;
                Console.WriteLine($"{id} | {current} | {previous} | {text ?? "<rejected>"} | {ms}");
            }
        }
        Console.WriteLine($"{Pairs.Length * 3} outputs, {rejected} rejected. Review meaning separately.");
        return rejected == 0 ? 0 : 1;
    }
}
