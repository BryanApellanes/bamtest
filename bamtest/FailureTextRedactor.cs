using System;
using System.Text.RegularExpressions;

namespace BamTest
{
    /// <summary>
    /// Removes credentials from test failure text before it leaves the build host in a <c>bam-test-run/1</c> record
    /// (bamtest#10). A record is copied into a product image and committed to a results repository whose history isn't
    /// rewritten, so a token echoed by a failing integration test would otherwise need rotating.
    /// <para>
    /// The plain-text credential shapes and their bounds mirror bambot's <c>Bam.Ai.Sessions.AuditRedactor</c>
    /// (<c>RemoveCredentialShapes</c>): the same <see cref="Mask"/>, the same patterns for PEM private keys, Authorization
    /// and cookie headers, Bearer tokens, URL user info, secret command-line flags (<c>--password x</c>, <c>-u user:pass</c>,
    /// <c>--cookie</c>), secret-named <c>name=value</c> and <c>"name": "value"</c> pairs, well-known key shapes and JWTs, a 250 ms timeout on every pattern, a length cap before the scan, and a fail-closed
    /// result when a scan times out. bamtest can't reference bambot, so the patterns are copied here until the scan moves
    /// into a framework library both can use (bam.base#87); keep the two in step until then. Left out on purpose: the
    /// structured walkers AuditRedactor runs for whole configuration documents (YAML <c>name</c>/<c>value</c> pairs,
    /// CloudFormation <c>ParameterKey</c>/<c>ParameterValue</c>, flat JSON objects and header tuples), which don't fit
    /// a one-line failure message. The shared type in bam.base#87 brings them along.
    /// </para>
    /// </summary>
    public static class FailureTextRedactor
    {
        /// <summary>
        /// What every redacted value is replaced with: <c>AuditRedactor.Placeholder</c>.
        /// </summary>
        public const string Mask = "[redacted]";

        /// <summary>
        /// The most characters scanned. Longer text is cut to this before the scan, so one huge line can't make the scan
        /// slow. A failure message is already one line of at most 300 characters (bam.test's <c>FailedTest</c>).
        /// </summary>
        public const int MaxLength = 16 * 1024;

        private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);

        private static readonly Regex PemPrivateKey = Pattern(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?(-----END [A-Z0-9 ]*PRIVATE KEY-----|$)");
        private static readonly Regex AuthorizationHeader = Pattern(@"(?i)(?<name>\b(?:(?:proxy-)?authorization|set-cookie|cookie))(?<sep>[""']?\s*[:=]\s*)(?!\[redacted\](?:[\s;,&""'}\]]|$))(?:\[(?:""(?:[^""\\]|\\.){0,4096}""|'[^']{0,4096}'|(?>[^\]""'\r\n]+)){0,64}\](?=\s*(?:[,;}\r\n]|$))|\[[^\r\n]*|""[^""]*""?|'[^']*'?|[^\r\n""'}]+)");
        private static readonly Regex Bearer = Pattern(@"(?i)\bbearer\s+[A-Za-z0-9._~+/=-]{8,}");
        private static readonly Regex Basic = Pattern(@"(?i)\bbasic\s+[A-Za-z0-9+/]{8,}={0,2}");
        // AuditRedactor's UrlUserInfo needs user:password; this one also takes a bare token as user info, up to the last
        // '@' before the host, with the scheme capped so the scan stays linear.
        private static readonly Regex UrlUserInfo = Pattern(@"(?<scheme>\b[a-zA-Z][a-zA-Z0-9+.\-]{0,31}://)[^/\s]*@");
        private static readonly Regex NamedSecret = Pattern(@"(?i)(?<![A-Za-z0-9_.-])(?<name>[A-Za-z0-9_.-]*(?:password|passwd|passphrase|pwd|secret|token|api[_-]?key|access[_-]?key|private[_-]?key|credentials?)[A-Za-z0-9_.-]*|(?:[A-Za-z0-9_.-]*[_.-])?pass|(?-i:[A-Za-z0-9]*[a-z0-9]Pass))(?<sep>[""']?\s*[=:]\s*)(?!\[redacted\](?:[\s;,&""'}\]]|$))(?:\[redacted\][^\s;,&""'}\]]+|""[^""]*""?|'[^']*'?|[^\s;,&""'}\]]+)");
        private static readonly Regex UserFlag = Pattern(@"(?<![A-Za-z0-9-])(?:(?<flag>-[uU]|--user|--proxy-user)(?<sep>\s+|=)|(?<flag>-[uU])(?<sep>)(?=[^\s=-]))(?!\[redacted\](?:[\s;,&""'}\]]|$))(?:""[^""]{0,256}:[^""]*""?|'[^']{0,256}:[^']*'?|[^\s""':]{0,256}:\S*)");
        private static readonly Regex CookieFlag = Pattern(@"(?<![A-Za-z0-9-])(?:(?<flag>--cookie)(?<sep>\s+|=)(?!\[redacted\])(?:""[^""]*""?|'[^']*'?|\S+)|(?<flag>-b)(?<sep>\s+|(?=[^\s=-]))(?!\[redacted\])(?:""[^""=]{0,256}=[^""]*""?|'[^'=]{0,256}=[^']*'?|[^\s""'=]{1,256}=\S*))");
        private static readonly Regex FlagSecret = Pattern(@"(?i)(?<flag>--(?:[a-z0-9]+-)*(?:password|passwd|passphrase|pwd|secret|token|api-?key|access-?key|private-?key|credentials?|pass))(?<sep>\s+|=)(?!\[redacted\](?:[\s;,&""'}\]]|$))(?:""[^""]*""?|'[^']*'?|\S+)");
        // Signed-URL and storage-connection values whose names NamedSecret doesn't match.
        private static readonly Regex SignatureValue = Pattern(@"(?i)(?<key>(?:[?&;](?:sig|signature|key)|\bAccountKey|\bSharedAccessSignature)=)(?!\[redacted\])[^&;#\s""']+");
        private static readonly Regex KnownKeyShapes = Pattern(@"\b(?:(?:sk|rk|pk)_(?:live|test)_[A-Za-z0-9]{8,}|whsec_[A-Za-z0-9]{8,}|sk-(?:ant-|proj-)?[A-Za-z0-9_-]{16,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{35}|xox[abposr]-[A-Za-z0-9-]{10,}|shp(?:at|ss|ca|pa)_[A-Za-z0-9]{16,})");
        private static readonly Regex Jwt = Pattern(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}");

        /// <summary>
        /// The text with credentials replaced by <see cref="Mask"/>, keeping the name or scheme so a reader still sees what
        /// was there. Text longer than <see cref="MaxLength"/> is cut first. If any pattern times out, the whole text is
        /// replaced by <see cref="Mask"/>: a record never keeps text it couldn't finish checking. Null stays null.
        /// </summary>
        /// <param name="text">The failure text.</param>
        /// <returns>The redacted text.</returns>
        public static string? Redact(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }
            string result = text.Length > MaxLength ? text.Substring(0, MaxLength) : text;
            try
            {
                result = PemPrivateKey.Replace(result, Mask);
                result = AuthorizationHeader.Replace(result, m => m.Groups["name"].Value + m.Groups["sep"].Value + Mask);
                result = Bearer.Replace(result, "Bearer " + Mask);
                result = Basic.Replace(result, "Basic " + Mask);
                result = UrlUserInfo.Replace(result, m => m.Groups["scheme"].Value + Mask + "@");
                result = UserFlag.Replace(result, m => m.Groups["flag"].Value + m.Groups["sep"].Value + Mask);
                result = CookieFlag.Replace(result, m => m.Groups["flag"].Value + m.Groups["sep"].Value + Mask);
                result = FlagSecret.Replace(result, m => m.Groups["flag"].Value + m.Groups["sep"].Value + Mask);
                result = NamedSecret.Replace(result, m => m.Groups["name"].Value + m.Groups["sep"].Value + Mask);
                result = SignatureValue.Replace(result, m => m.Groups["key"].Value + Mask);
                result = KnownKeyShapes.Replace(result, Mask);
                result = Jwt.Replace(result, Mask);
                return result;
            }
            catch (RegexMatchTimeoutException)
            {
                return Mask;
            }
        }

        private static Regex Pattern(string pattern) => new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Compiled, Timeout);
    }
}
