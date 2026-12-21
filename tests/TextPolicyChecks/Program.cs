using ScreenTranslate.WindowLab;

// Only synthetic text and the checked-in test corpus. No screen, network or model access.
int checks = 0;
var failures = new List<string>();
void Check(bool condition, string name)
{
    checks++;
    if (!condition) failures.Add($"Check {checks} failed ({name})");
}

foreach (string title in new[]
{
    "Sign in", "Checkout", "Log In - Example", "Account | SIGN-IN", "Sign in to your account – Browser",
    "Secure checkout | Demo", "Payment details", "模拟登录页", "确认支付 - 商店", "ログイン画面", "お支払い",
    " Sign in | Example — Browser ", "Shop: Checkout - Browser", "Confirm payment", "账号登录", "安全支付",
    "Log  in – Browser", "Sign-in page", "Sign in with Example", "Mock payment form", "アカウントログイン"
})
    Check(TextPolicy.SensitiveTitle(title), $"private title ({title})");

foreach (string title in new[]
{
    "", "Welcome", "How to sign in - Support", "Learn more about payments", "Sign in troubleshooting",
    "Checkout instructions", "My recipe – Browser", "登录问题指南", "お支払いについて",
    "Sign in help", "How to check out", "Payments", "Login problems – Browser", "Signing in", "Pin to taskbar"
})
    Check(!TextPolicy.SensitiveTitle(title), $"ordinary title ({title})");

string[][] forms =
[
    ["Password", "Sign in"], ["Card number", "Pay now"], ["Username", "Login"], ["Email or phone", "Sign in"],
    ["Enter your verification code"], ["Welcome", "••••••••"], ["CVV", "Expiry date"], ["Payment method", "Checkout"],
    ["邮箱", "登录"], ["请输入密码"], ["ログイン", "メールアドレス"], ["カード番号", "お支払い"],
    ["Sign in", "Password:"], ["Pay now", "Card number *"], ["Sign in", "Email address *"],
    ["Sign in", "Email or username"], ["Checkout", "Billing address"], ["Order total: $5.00", "Pay now"],
    ["用户名", "账号登录"], ["支付方式", "确认支付"], ["カード番号を入力してください"], ["Enter your one-time code"],
    ["Password Sign in"], ["Card number Pay now"], ["Email:", "Log in"],
    ["Enter your current password"], ["Your verification code is 123 456"], ["Credit card number", "Checkout"],
    ["Enter the one-time password"], ["Card  number", "Pay now"], ["パスワードを入力してください"]
];
foreach (string[] form in forms)
    Check(TextPolicy.SensitivePage(form), $"private OCR page ({string.Join(" / ", form)})");

string[][] articles =
[
    [], ["Sign in", "Explore", "Latest news"], ["Sign in", "Sign in", "Try now"], ["Checkout", "Browse our shop"],
    ["Payment methods explained", "Learn more"], ["Sign in", "Password management tips", "Read this guide"],
    ["Your session has expired. Please sign in again."], ["ログイン", "お知らせ"],
    ["Sign in"], ["Checkout"], ["Pay now"], ["Sign in", "Checkout"], ["Payment method"],
    ["Sign in", "Email us for help"], ["Email notifications", "Sign in"], ["Payment methods explained", "Checkout"],
    ["Password management tips", "Sign in"], ["Sign in", "Email newsletter"], ["Sign in again to continue"]
];
foreach (string[] article in articles)
    Check(!TextPolicy.SensitivePage(article), $"ordinary OCR page ({string.Join(" / ", article)})");

foreach (string source in new[]
{
    "", " ", "123456", "0x80070005", "E-0042", "ERR_NOT_FOUND", "Ctrl+Shift+F9", "Shift", "config.yaml",
    "https://example.com/help?a=1", "example.com", "www.example.com/about", @"C:\Program Files\example", "/usr/bin",
    @"..\docs\README.md", "src/app/Main.cs", "設定", "已有中文 Open", "パスワード", "OTP 987321", "PIN: 0000",
    "Password: mock", "Confirm password", "Email address", "verification code", "验证码 987321", "認証コードを入力",
    "Card number: 0000 0000 0000 0000", "CVV", "••••", "A1b2C3", "Mock!w0rd", "abc@example.test",
    "const count = 1;", "using System;", "return value", "def test():", "print(x)", "a == b", "x => x",
    "git status", "npm run test", "python main.py", "dotnet build", "SELECT id FROM entries", "line\nmore",
    "中文", "保存", "Save 已保存", "保存 123", "密碼", "メールアドレス", "日本語", "設定変更",
    "CTRL", "Ctrl + S", "Esc", "F12", "CTRL+SHIFT+P", "Alt+F4", "Shift+Tab", "Ctrl+/", "Ctrl+,",
    ".env", "archive.tar.gz", "https://example.com/wiki/Title_(test)", "ftp://example.test", "foo_bar",
    "console.log(value)", "int number = 100;", "if (ready)", "foo(bar)", "git checkout -b sample", "npm install",
    "Please use API_KEY", "Code: 123456", "Account password: example", "Please read \u0000carefully",
    "Use send(value) to continue", "Use `git status` here", "Code: 012 345", "Your verification code is 234-567",
    "http://localhost:8080/path?query=1#start", "ftp://example.test/notes.txt", "Press\tEnter", new string('A', 4097)
})
    Check(!TextPolicy.CanTranslate(source), $"protected or sensitive source ({source[..Math.Min(source.Length, 70)]})");

foreach (string source in new[]
{
    "Save", "OK", "Sign in", "Continue?", "Login", "ﾃｽﾄ", "もういいよ。", "Return to title",
    "Checkout", "Sign in again", "Email us for help", "Press Ctrl + S", "Use version v1.2", "Pin to taskbar"
})
    Check(TextPolicy.CanTranslate(source), $"translatable label ({source})");

string root = Path.Combine(AppContext.BaseDirectory, "../../../../../");
var rows = File.ReadLines(Path.Combine(root, "docs/testing/TRANSLATION-INPUTS.md"))
    .Where(line => line.StartsWith("| EN") || line.StartsWith("| JA")).Select(line => line.Split('|')[2].Trim()).ToArray();
Check(rows.Length == 24, "T07 input count");
foreach (string source in rows)
    Check(TextPolicy.CanTranslate(source), $"T07 source retained ({source})");

(string source, string result)[] valid =
[
    ("Press Ctrl+S to save.", "按Ctrl+S保存。"),
    ("Hold Shift to walk.", "按住 Shift 步行。"),
    ("Could not open config.yaml (error 0x80070005).", "无法打开 config.yaml（错误 0x80070005）。"),
    ("詳細は https://example.com/help を参照してください。", "请参阅https://example.com/help。"),
    ("Open https://example.com/a?x=2&y=1.", "打开 https://example.com/a?x=2&y=1。"),
    ("Save 12.5% on 2 items.", "节省12.5%，共2件。"),
    ("Pairing failed (BT-007). Try again.", "配对失败（BT-007）。请重试。"),
    ("同期に失敗しました（E-0042）。", "同步失败（E-0042）。"),
    ("Press Ctrl + S", "按Ctrl + S"), ("Use Ctrl+/ or Ctrl+,", "按Ctrl+/或Ctrl+,"),
    ("Press F12 to open the menu.", "按F12打开菜单。"), ("Select item 25 of 200.", "选择第25项，共200项。"),
    ("Error AB12CD", "错误AB12CD"), ("Visit https://example.com/wiki/Title_(test)", "访问https://example.com/wiki/Title_(test)"),
    ("See https://example.com/a?x=12&y=3#part.", "请看https://example.com/a?x=12&y=3#part。"),
    ("Read the guide (https://example.com/docs).", "阅读指南（https://example.com/docs）。"),
    ("Open user_name.", "打开user_name。"), ("Visit http://localhost:8080", "访问http://localhost:8080")
];
foreach (var (source, result) in valid)
    Check(TextPolicy.Guard(source, result) == result, $"unchanged protected token ({source})");
Check(TextPolicy.Guard("Press Ctrl+S again", "請再次按 Ctrl + S") == "请再次按 Ctrl+S", "simplify and restore shortcut");

(string source, string result)[] invalid =
[
    ("Continue", ""), ("Continue", "Continue"), ("Continue", "次へ進む"), ("密碼", "密码"),
    ("Password: mock", "密码"), ("Status", "状态\n多行"), ("Only 5 items.", "仅剩6件。"),
    ("Save 12.5% today.", "今天节省12.5。"), ("Total -5", "合计5"), ("10 of 10", "共10件"),
    ("Press Ctrl+S", "按Ctrl+X"), ("Hold Shift", "长按"), ("Error E-0042", "错误 E-42"),
    ("Error BT-007", "错误 BS-007"), ("Error 0xABCD", "错误 0xabcd"), ("Error ERR_NOT_FOUND", "错误 ERR_NOT_KNOWN"),
    ("Open config.yaml", "打开config.yml"), ("Read notes.tar.gz", "阅读文件notes.gz"), ("Item count", "共10个"),
    ("See https://example.com/help", "参阅https://example.com/other"),
    ("Open https://example.com?a=1&b=2", "打开 https://example.com?a=1&b=3"),
    ("Press Ctrl+Shift+F9", "按Ctrl+Shift+F8"), ("Press Ctrl+/", "按Ctrl+."), ("Press Ctrl+,", "按Ctrl+."),
    ("Press F12", "按F1"), ("Press Alt+Tab", "按Tab"), ("Press CTRL", "按ALT"),
    ("Go 2 then 5", "前往5再去2"), ("Version v1.2", "版本v1.3"), ("Read -3.14%", "读取3.14%"),
    ("Error AB12CD", "错误 AB12EF"), ("Error 123-ABC", "错误 123-DEF"),
    ("Visit https://example.com/wiki/Title_(test)", "访问https://example.com/wiki/Title_(other)"),
    ("See https://example.com/path#A", "查看https://example.com/path#B"),
    ("Open file.txt", "打开文件"), ("Save", "保存 https://example.com"), ("Open", "打\u0000开"),
    ("Open user_name.", "打开 user_info。"), ("Before -20 after +10", "之前20，之后+10"),
    ("Visit http://localhost:8080", "访问http://localhost:80"), ("Open", new string('开', 4097))
];
foreach (var (source, result) in invalid)
    Check(TextPolicy.Guard(source, result) == null, $"unsafe result ({source})");

if (failures.Count != 0)
    throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
Console.WriteLine($"PASS {checks} text-policy checks (synthetic privacy, protected text, T07 source eligibility)");
