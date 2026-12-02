using System.Text.RegularExpressions;

namespace ClipPin;

/// <summary>
/// 복사한 텍스트가 비밀값(키·토큰·비밀번호·카드번호 등)인지 알아본다.
/// 이름이 분명한 형식(패턴)을 먼저 보고, 없으면 "무작위 문자열처럼 생겼는지"를 추정한다.
/// 추정은 틀릴 수 있어서(일반 문자열을 비밀로, 비밀을 일반으로) 결과 이름에 "(추정)"을 붙이고,
/// 사용자가 항목마다 직접 비밀 지정/해제할 수 있게 해 둔다.
/// </summary>
static class SecretDetector
{
    #region 설정값

    /// <summary>이보다 긴 텍스트는 검사하지 않는다 (문서·코드 덩어리는 비밀 한 줄이 아니고, 검사 비용도 크다).</summary>
    const int MaxLength = 20_000;

    /// <summary>정규식 한 번의 최대 실행 시간. 이상한 입력으로 검사가 멈추는 일(ReDoS)을 막는다.</summary>
    static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

    static Regex R(string pattern) => new(pattern, RegexOptions.CultureInvariant, RegexTimeout);

    #endregion

    #region 이름이 분명한 형식

    /// <summary>
    /// (이름, 패턴, 검사할 최대 길이). 짧은 텍스트에서만 의미가 있는 패턴은 길이를 제한해
    /// 긴 문서 속의 우연한 일치("password: ..." 같은 설명문)를 줄인다.
    /// </summary>
    static readonly (string Kind, Regex Rx, int MaxLen)[] Known =
    [
        ("개인 키", R(@"-----BEGIN (?:[A-Z]+ )*PRIVATE KEY(?: BLOCK)?-----"), MaxLength),
        ("JWT 토큰", R(@"^eyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}$"), 4096),
        ("AWS 키", R(@"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b"), 2000),
        ("GitHub 토큰", R(@"\b(?:gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{40,})\b"), 2000),
        ("Slack 토큰", R(@"\bxox[abprs]-[A-Za-z0-9-]{10,}"), 2000),
        ("Google API 키", R(@"\bAIza[0-9A-Za-z_-]{35}\b"), 2000),
        ("Stripe 키", R(@"\b[sr]k_(?:live|test)_[0-9A-Za-z]{16,}"), 2000),
        ("API 키", R(@"\bsk-[A-Za-z0-9_-]{20,}"), 2000),
        ("인증 토큰", R(@"(?i)\bbearer\s+[A-Za-z0-9._~+/=-]{20,}"), 2000),
        // 주소에 사용자:비밀번호@ 가 들어 있는 접속 정보 (예: postgres://user:pass@host/db)
        ("접속 정보", R(@"\b[a-z][a-z0-9+.-]*://[^\s:@/]+:[^\s@/]+@\S+"), 2000),
    ];

    /// <summary>
    /// password=..., "api_key": "..." 처럼 이름 뒤에 값이 오는 설정. 값은 6자 이상이어야 하고 함수 호출·괄호 같은 코드는 제외한다.
    /// 이름 앞뒤는 영숫자가 아니면 되므로 DB_PASSWORD, "api_key" 도 잡힌다 (\b는 _를 글자로 봐서 쓰지 않았다).
    /// 값(v)과 따옴표(q)를 따로 잡아 두는 이유: 따옴표 없이 글자로만 된 값은 비밀번호가 아니라
    /// "password: string;" 같은 코드 선언일 가능성이 커서 제외하기 위해서다.
    /// </summary>
    static readonly Regex KeyValue = R(@"(?i)(?<![A-Za-z0-9])(?:password|passwd|pwd|secret|api[_-]?key|access[_-]?token|auth[_-]?token|client[_-]?secret|private[_-]?key)(?![A-Za-z0-9])[""']?\s*[:=]\s*(?<q>[""']?)(?<v>[^\s""'()<>{},;]{6,})");

    #endregion

    #region 판별

    /// <summary>
    /// 비밀값이면 그 종류 이름("API 키", "카드번호" ...)을, 아니면 null을 돌려준다.
    /// 검사 도중 오류(정규식 시간 초과 등)가 나면 "비밀 아님"으로 본다 (복사 기록을 막지 않는다).
    /// </summary>
    public static string? Detect(string text)
    {
        var t = text.Trim();
        if (t.Length == 0 || t.Length > MaxLength) return null;

        try
        {
            foreach (var (kind, rx, maxLen) in Known)
                if (t.Length <= maxLen && rx.IsMatch(t)) return kind;

            if (t.Length <= 2000 && HasKeyValueSecret(t)) return "비밀번호 설정";
            if (IsCardNumber(t)) return "카드번호";
            if (IsKoreanResidentNumber(t)) return "주민등록번호";
            if (LooksLikeToken(t)) return "토큰/키(추정)";
            if (LooksLikePassword(t)) return "비밀번호(추정)";
        }
        catch (RegexMatchTimeoutException) { }
        return null;
    }

    /// <summary>
    /// 목록에 보여 줄 가린 문자열. 종류 이름 + ●●●● + (공백 없는 12자 이상이면) 끝 4글자.
    /// 끝 글자는 여러 비밀 항목을 구분하는 데 쓴다. 개인 키처럼 여러 줄이거나 공백이 있으면 끝 글자를 보이지 않는다.
    /// 카드번호는 공백·하이픈을 뺀 숫자의 끝 4자리를 보인다 (카드를 구분할 때 관례적으로 쓰는 부분).
    /// </summary>
    public static string Mask(string? text, string? kind)
    {
        var t = (text ?? "").Trim();
        var tail = kind == "카드번호" ? new string(t.Where(char.IsAsciiDigit).ToArray())[^4..]
            : t.Length >= 12 && !t.Any(char.IsWhiteSpace) ? t[^4..] : "";
        return $"🔒 {(string.IsNullOrEmpty(kind) ? "비밀" : kind)}  ••••••••{tail}";
    }

    /// <summary>"이름 = 값" 형태에서 값이 비밀번호처럼 보이는 줄이 하나라도 있는지. 따옴표 없이 글자로만 된 값은 코드로 보고 건너뛴다.</summary>
    static bool HasKeyValueSecret(string t)
    {
        foreach (Match m in KeyValue.Matches(t))
            if (m.Groups["q"].Length > 0 || !m.Groups["v"].Value.All(char.IsLetter)) return true;
        return false;
    }

    #endregion

    #region 숫자 형식 검사

    /// <summary>공백·하이픈만 섞인 13~19자리 숫자이고 Luhn 검사를 통과하면 카드번호로 본다 (전화번호·일반 숫자와 구분).</summary>
    static bool IsCardNumber(string t)
    {
        if (t.Length is < 13 or > 23 || !t.All(c => char.IsAsciiDigit(c) || c is ' ' or '-')) return false;
        var digits = t.Where(char.IsAsciiDigit).Select(c => c - '0').ToArray();
        if (digits.Length is < 13 or > 19 || digits.Distinct().Count() == 1) return false;

        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var d = digits[digits.Length - 1 - i];
            if (i % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
        }
        return sum % 10 == 0;
    }

    /// <summary>
    /// 주민등록번호 형식(생년월일 6자리 + 성별 1~4 + 6자리). 하이픈이 있으면 형식만 맞아도 인정하고,
    /// 하이픈 없는 13자리 숫자는 일반 숫자와 섞이기 쉬워 검증 숫자까지 맞을 때만 인정한다
    /// (2020년 이후 발급 번호는 검증 숫자 규칙이 없어 하이픈 있는 형식은 형식만 본다).
    /// </summary>
    static bool IsKoreanResidentNumber(string t)
    {
        var m = Regex.Match(t, @"^(\d{2})(\d{2})(\d{2})(-?)([1-4])(\d{6})$", RegexOptions.CultureInvariant, RegexTimeout);
        if (!m.Success) return false;

        var month = int.Parse(m.Groups[2].Value);
        var day = int.Parse(m.Groups[3].Value);
        if (month is < 1 or > 12 || day is < 1 or > 31) return false;
        if (m.Groups[4].Length == 1) return true;

        var d = (m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + m.Groups[5].Value + m.Groups[6].Value).Select(c => c - '0').ToArray();
        int[] weights = [2, 3, 4, 5, 6, 7, 8, 9, 2, 3, 4, 5];
        var sum = 0;
        for (var i = 0; i < 12; i++) sum += d[i] * weights[i];
        return (11 - sum % 11) % 10 == d[12];
    }

    #endregion

    #region 무작위 문자열 추정

    /// <summary>
    /// 공백 없는 20~128자의 영숫자 덩어리가 "무작위처럼" 보이면 토큰/키로 추정한다.
    /// 영어 단어·변수 이름은 대소문자·숫자가 단어 경계에서만 바뀌고 글자 분포가 치우쳐 있는 반면,
    /// 무작위 키는 문자 종류가 자주 바뀌고(전환 비율) 글자가 고르게 퍼져 있다(엔트로피).
    /// UUID와 해시(MD5·SHA-1·SHA-256: 16진수 32/40/64자)는 비밀이 아니라 식별자인 경우가 많아 제외한다.
    /// </summary>
    static bool LooksLikeToken(string t)
    {
        if (t.Length is < 20 or > 128 || !t.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=' or '_' or '-')) return false;
        if (Regex.IsMatch(t, @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$", RegexOptions.CultureInvariant, RegexTimeout)) return false;
        if (t.Length is 32 or 40 or 64 && t.All(char.IsAsciiHexDigit)) return false;
        if (!t.Any(char.IsAsciiLetter) || !t.Any(char.IsAsciiDigit)) return false;

        return Entropy(t) >= 3.3 && TransitionRatio(t) >= 0.35;
    }

    /// <summary>
    /// 공백 없는 8~40자에 대문자·소문자·숫자·특수문자가 모두 있으면 비밀번호로 추정한다.
    /// 경로·주소·파일 이름·버전에 흔한 . / \ : _ - 는 특수문자로 치지 않아 그런 문자열이 걸리지 않게 한다.
    /// </summary>
    static bool LooksLikePassword(string t)
    {
        if (t.Length is < 8 or > 40 || t.Any(char.IsWhiteSpace)) return false;
        const string symbols = "!@#$%^&*()+=[]{}<>?~|;,";
        return t.Any(char.IsAsciiLetterUpper) && t.Any(char.IsAsciiLetterLower) && t.Any(char.IsAsciiDigit) && t.Any(c => symbols.Contains(c));
    }

    /// <summary>글자 하나당 평균 정보량(비트). 같은 글자가 반복될수록 낮고, 고르게 퍼질수록 높다.</summary>
    static double Entropy(string t)
    {
        var e = 0.0;
        foreach (var g in t.GroupBy(c => c))
        {
            var p = (double)g.Count() / t.Length;
            e -= p * Math.Log2(p);
        }
        return e;
    }

    /// <summary>이웃한 두 글자의 종류(대문자·소문자·숫자·기타)가 다른 비율. 무작위 문자열은 높고 camelCase 이름은 낮다.</summary>
    static double TransitionRatio(string t)
    {
        static int Class(char c) => char.IsAsciiLetterUpper(c) ? 0 : char.IsAsciiLetterLower(c) ? 1 : char.IsAsciiDigit(c) ? 2 : 3;
        var changes = 0;
        for (var i = 1; i < t.Length; i++) if (Class(t[i]) != Class(t[i - 1])) changes++;
        return (double)changes / (t.Length - 1);
    }

    #endregion
}
