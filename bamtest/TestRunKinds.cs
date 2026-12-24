using Bam.Test;

namespace BamTest
{
    /// <summary>
    /// Maps bamtest's test switches to the <see cref="TestRunKind"/> a <c>bam-test-run/1</c> record carries (bamtest#10).
    /// </summary>
    public static class TestRunKinds
    {
        /// <summary>
        /// The kind of tests a switch runs: <c>ut</c> is <see cref="TestRunKind.Unit"/>, <c>spec</c> is
        /// <see cref="TestRunKind.Spec"/>, <c>it</c> is <see cref="TestRunKind.Integration"/>, and anything else is
        /// <see cref="TestRunKind.Unknown"/>. Leading dashes or a slash are ignored, and case doesn't matter.
        /// </summary>
        /// <param name="testSwitch">The switch, with or without its leading dashes.</param>
        /// <returns>The kind.</returns>
        public static TestRunKind FromSwitch(string? testSwitch)
        {
            string name = (testSwitch ?? string.Empty).TrimStart('-', '/').ToLowerInvariant();
            return name switch
            {
                "ut" => TestRunKind.Unit,
                "spec" => TestRunKind.Spec,
                "it" => TestRunKind.Integration,
                _ => TestRunKind.Unknown
            };
        }
    }
}
