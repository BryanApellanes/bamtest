using System.Text.RegularExpressions;

namespace BamTest
{
    /// <summary>
    /// Removes credentials from test failure text before it leaves the build host in a <c>bam-test-run/1</c> record
    /// (bamtest#10, bamtest#16's security review). A record is copied into a product image and committed to a results
    /// repository whose history isn't rewritten, so a token echoed by a failing integration test would otherwise need
    /// rotating. No <c>Bam.*</c> library has a redaction primitive yet, so this one lives in bamtest; it could move into
    /// the framework once something else needs it.
    /// </summary>
    public static class FailureTextRedactor
    {
        /// <summary>
        /// What every redacted value is replaced with.
        /// </summary>
        public const string Mask = "***";

        private static readonly Regex UrlUserInfo = new Regex(@"(?<scheme>\b[a-zA-Z][a-zA-Z0-9+.\-]*://)[^/\s@]+@", RegexOptions.Compiled);
        private static readonly Regex SecretQueryValue = new Regex(@"(?<key>[?&](?:access_token|token|password|pwd|secret|key|api_key|apikey)=)[^&#\s]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ConnectionStringPassword = new Regex(@"(?<key>\b(?:Password|Pwd)\s*=\s*)(?:""[^""]*""|'[^']*'|[^;\s]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex BearerToken = new Regex(@"(?<key>\bBearer\s+)[A-Za-z0-9\-._~+/]+=*", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex KnownTokenPrefix = new Regex(@"\b(?:ghp_|gho_|ghs_|ghu_|ghr_|github_pat_|sk_live_|sk_test_|rk_live_|rk_test_|whsec_)[A-Za-z0-9_]+", RegexOptions.Compiled);

        /// <summary>
        /// The text with credentials masked: URL user info (<c>scheme://user:pass@</c>, <c>scheme://token@</c>), the
        /// values of secret-named query parameters, connection-string <c>Password=</c>/<c>Pwd=</c> values, <c>Bearer</c>
        /// tokens, and tokens with a well-known prefix (GitHub <c>ghp_</c> and kin, Stripe <c>sk_live_</c>,
        /// <c>sk_test_</c>, <c>whsec_</c>). The key or scheme stays so a reader still sees what was there. Null stays null.
        /// </summary>
        /// <param name="text">The failure text.</param>
        /// <returns>The redacted text.</returns>
        public static string? Redact(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }
            string result = UrlUserInfo.Replace(text, m => m.Groups["scheme"].Value + Mask + "@");
            result = SecretQueryValue.Replace(result, m => m.Groups["key"].Value + Mask);
            result = ConnectionStringPassword.Replace(result, m => m.Groups["key"].Value + Mask);
            result = BearerToken.Replace(result, m => m.Groups["key"].Value + Mask);
            result = KnownTokenPrefix.Replace(result, Mask);
            return result;
        }
    }
}
