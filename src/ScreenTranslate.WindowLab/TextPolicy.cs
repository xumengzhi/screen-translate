using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace ScreenTranslate.WindowLab;

// These checks only see a title or OCR text. They cannot identify every form or hidden input.
internal static class TextPolicy
{
    private static Regex Labels(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private const string SignIn = @"sign[\s-]*in|log[\s-]*in|(?:账号|帐号|账户|用户)?登录|登入|登錄|(?:アカウント)?ログイン|サインイン";
    private const string Checkout = @"check[\s-]*out|(?:confirm )?payment|pay now|(?:确认|立即)?(?:支付|付款)|结账|結帳|お支払い|決済";
    private const string Secret = @"(?:new |current )?password|passcode|one[ -]?time (?:code|password)|verification code|security code|"
        + @"authentication code|otp|pin(?!\s+to\b)|captcha|(?:credit )?card\s+number|name on card|cvv2?|cvc2?|"
        + @"密码|密碼|验证码|驗證碼|银行卡号|信用卡号|安全码|パスワード|暗証番号|認証コード|カード番号|セキュリティコード";

    // Browser titles commonly concatenate the page, site and application names.
    private static readonly Regex PrivateTitle = Labels(
        @"(?:^|[-–—·|:：»]\s*)(?:(?:secure|user|account|test|mock|模拟|安全)\s*)?"
        + $@"(?:{SignIn}|{Checkout}|reset password|two[ -]factor authentication|{Secret})"
        + @"(?:\s*(?:page|form|details|confirmation|页面?|界面|确认|画面))?(?:$|\s*[-–—·|:：»]|\s+(?:to|with|for)\s)");

    // Allow an OCR row to combine a field and the adjacent submit button.
    private const string FieldEnd = @"(?:$|\s*[:*：]|\s+(?:is|sent|here|\d)|を入力"
        + $@"|\s+(?:{SignIn}|{Checkout})$)";
    private static readonly Regex FormField = Labels(
        $@"^(?:(?:enter|confirm|type)(?: your| the)? |your |请输入|输入|お客様の)?(?:{Secret}){FieldEnd}"
        + @"|(?:[•●∙*]\s*){4}|(?<!\d)(?:\d[ -]?){13,19}(?!\d)");
    private const string Account = @"user\s*name|e-?mail(?: address)?|phone(?: number)?";
    private static readonly Regex AccountField = Labels(
        $@"^(?:(?:{Account})(?: or (?:{Account}))?|用户名|账号|邮箱|手机号|メールアドレス|ユーザー名)(?:$|\s*[:*：])");
    private static readonly Regex LoginAction = Labels($@"^(?:{SignIn})(?:$|\s|する)|^forgot (?:your )?password");
    private static readonly Regex PaymentAction = Labels($@"^(?:{Checkout}|place order)(?:$|\s+(?:now|securely|with)\b)");
    private static readonly Regex Billing = Labels(
        @"^(?:billing address|payment method|credit card|expiry date|expiration date|order total|total due|支付方式|信用卡|有効期限)"
        + @"(?:$|\s*[:*：]|\s+[$£€¥\d])");

    internal static bool SensitiveTitle(string title) => PrivateTitle.IsMatch(title.Trim());

    internal static bool SensitivePage(IEnumerable<string> lines)
    {
        // A navigation bar often has a Sign in or Checkout button on every ordinary page.
        bool login = false, account = false, payment = false, billing = false;
        foreach (string text in lines)
        {
            string line = text.Trim();
            if (FormField.IsMatch(line)) return true;
            login |= LoginAction.IsMatch(line);
            account |= AccountField.IsMatch(line);
            payment |= PaymentAction.IsMatch(line);
            billing |= Billing.IsMatch(line);
            if ((login && account) || (payment && billing)) return true;
        }
        return false;
    }

    private static readonly Regex PrivateLine = Labels(
        $@"(?<![a-z])(?:{Secret}|api[ _-]?key|access[ _-]?token|secret key)(?![a-z])|"
        + @"\S+@\S+|(?:^|\s)code\s*[:#]?\s*(?:\d[ -]?){4,8}(?!\d)");
    private static readonly Regex Code = new(
        @"^(?:[<>{}$#]|//|(?:import|using|def|return|function|const|var|let|class|public|private|static)\s|"
        + @"(?:if|while|for|switch|catch)\s*\(|(?i:git|npm|npx|pip|python3?|node|dotnet|curl|sudo|bash|powershell|cmd|cd|mkdir|rm|echo)\s|"
        + @"(?i:select .* from |insert into |update .* set |delete from ))"
        + @"|`|\b[a-zA-Z_]\w*(?:\.\w+)*\("
        + @"|[{};]$|=>|==|::|!=|&&|\|\||\w\s*=\s*\S|(?:^|\s)--[a-zA-Z]");
    private static readonly Regex Path = new(@"[a-zA-Z]:[\\/]|\\|(?:^|\s)(?:~?|\.\.?)/\S|[\w.-]+/[\w.-]+");
    private static readonly Regex Kana = new(@"[ぁ-ゖァ-ヺｦ-ﾝ]");
    private static readonly Regex Han = new(@"[\u3400-\u9fff]");

    // ASCII boundaries allow a protected token to touch the surrounding Chinese characters.
    private const string UriChar = @"[A-Za-z0-9._~:/?#@!$&*+,;=%'-]";
    private const string Address = @"(?i:https?://|ftp://|www\.)" + $@"(?:{UriChar}|\({UriChar}*\))+(?<![.,;!])";
    private const string Chord = @"(?i:Ctrl|Control|Shift|Alt|Win|Cmd)(?:\s*\+\s*(?:[A-Za-z0-9]+|[+.,;/=\[\]\\'-]))+";
    private static readonly Regex Url = new(Address);
    private static readonly Regex Shortcut = new(Chord);
    private static readonly Regex Protected = new(
        Address + "|" + Chord
        + @"|(?<![A-Za-z])(?i:Ctrl|Shift|Alt|Esc|F\d{1,2})(?![A-Za-z0-9])"
        + @"|(?<![A-Za-z0-9_.-])[A-Za-z0-9_.-]*\.[A-Za-z][A-Za-z0-9]{0,15}(?![A-Za-z0-9])"
        + @"|0[xX][0-9a-fA-F]+|(?<![A-Za-z0-9_])[A-Za-z]+[-_]?\d+[A-Za-z0-9]*|[A-Za-z]+(?:_[A-Za-z0-9]+)+"
        + @"|[+-]?\d+(?:[.,]\d+)*(?:%|-[A-Z]+)?");

    internal static bool CanTranslate(string line)
    {
        line = line.Trim();
        if (line.Length is 0 or > 4096 || line.Any(char.IsControl)) return false;
        string plain = Shortcut.Replace(Url.Replace(line, " "), " ").Trim();
        if (FormField.IsMatch(plain) || PrivateLine.IsMatch(plain) || AccountField.IsMatch(plain)
            || Code.IsMatch(plain) || Path.IsMatch(plain)) return false;
        if (Kana.IsMatch(plain)) return true;
        if (Han.IsMatch(plain)) return false; // No kana evidence to disambiguate a Han-only label.

        // Opaque mixed tokens include many passwords and alphanumeric verification codes.
        if (!plain.Any(char.IsWhiteSpace) && (plain.Any(char.IsDigit) || plain.IndexOfAny(['_', '@', '#', '$', '%', '&']) >= 0))
            return false;
        return Protected.Replace(plain, " ").Any(char.IsAsciiLetter);
    }

    // Keep the neutral prompt for protected tokens and conditions: on a small
    // model freer wording can turn "until" into "after" or lose a prerequisite.
    private static readonly Regex Constraint = Labels(
        @"\b(?:until|unless|without|except|if)\b|まで|なければ|ないと|ない限り|以外");
    // Short English commands are especially easy to soften into suggestions.
    private static readonly Regex Command = Labels(@"^[a-z]+(?: [a-z]+)?[.!]$|^(?:don['’]t|do not|never)\b");

    internal static bool IsDialogue(string source) =>
        source.TrimEnd() is [.., '.' or '?' or '!' or '。' or '？' or '！' or '…']
        && !Protected.IsMatch(source) && !Constraint.IsMatch(source) && !Command.IsMatch(source)
        && CanTranslate(source);

    // The small model can mistake a preceding question for the text to translate.
    // Restrict context to a single English question and a short referential reply.
    private static readonly Regex Question = Labels(
        @"^(?:who|what|where|when|which|whose|why|how|is|are|was|were|do|did|does|can|could|have|has|will|would)\b[a-z ,’'-]+\?$");
    private static readonly Regex Reply = Labels(
        @"^(?:(?:it|he|she|that|this)(?:['’]s| is| was)|(?:they|these|those)(?:['’]re| are| were)) [a-z][a-z ,’'-]*[.!]$");
    private static readonly Regex ReplyStart = Labels(@"^(?:it|he|she|that|this|they|these|those)\b[a-z ,’'-]*$");

    internal static bool IsReplyStart(string source) =>
        source.Length < 64 && ReplyStart.IsMatch(source) && CanTranslate(source)
        && !Constraint.IsMatch(source) && !Protected.IsMatch(source);

    internal static bool IsContextQuestion(string source) =>
        source.Length is >= 6 and <= 96 && Question.IsMatch(source) && IsDialogue(source);

    internal static bool IsContextReply(string source) =>
        source.Length is >= 5 and <= 64 && Reply.IsMatch(source) && IsDialogue(source);

    internal static string? Guard(string source, string result)
    {
        result = result.Trim();
        if (!CanTranslate(source) || result.Length is 0 or > 4096 || result.Any(char.IsControl)
            || !Han.IsMatch(result) || Kana.IsMatch(result)) return null;

        // The local model sometimes inserts spaces in a chord. Do not guess changed keys.
        var chords = Shortcut.Matches(source);
        if (chords.Count > 0)
        {
            int index = 0;
            result = Shortcut.Replace(result, match =>
            {
                if (index == chords.Count) return match.Value;
                string original = chords[index++].Value;
                return original.Replace(" ", "") == match.Value.Replace(" ", "") ? original : match.Value;
            });
        }
        result = Simplified(result);
        return result.Length is > 0 and <= 4096 && Protected.Matches(source).Select(m => m.Value)
            .SequenceEqual(Protected.Matches(result).Select(m => m.Value)) ? result : null;
    }

    private static string Simplified(string text)
    {
        const uint SimplifiedChinese = 0x02000000;
        int size = LCMapStringEx("zh-CN", SimplifiedChinese, text, text.Length, null, 0, 0, 0, 0);
        if (size <= 0) return "";
        var buffer = new char[size];
        int count = LCMapStringEx("zh-CN", SimplifiedChinese, text, text.Length, buffer, size, 0, 0, 0);
        return new string(buffer, 0, count);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int LCMapStringEx(string locale, uint flags, string source, int length,
        [Out] char[]? destination, int capacity, nint version, nint reserved, nint sortHandle);
}
