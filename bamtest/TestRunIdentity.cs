using System;
using System.Diagnostics;
using System.IO;

namespace BamTest
{
    /// <summary>
    /// What a <c>bam-test-run/1</c> record says was tested: the repository, its commit, and the bamtk commit inside it
    /// (bamtest#10).
    /// </summary>
    /// <param name="Repo">The repository as <c>owner/name</c>, or empty when unknown.</param>
    /// <param name="Commit">The full commit SHA tested, or empty when unknown.</param>
    /// <param name="FrameworkCommit">The bamtk commit the repository embeds, or null.</param>
    public sealed record TestRunIdentity(string Repo, string Commit, string? FrameworkCommit)
    {
        /// <summary>
        /// The path at which a product repository embeds bamtk as a submodule.
        /// </summary>
        public const string FrameworkSubmodulePath = ".bam/submodules/bamtk";

        /// <summary>
        /// Resolves the identity from explicit values, falling back to git in <paramref name="directory"/> for any value
        /// not given: <c>git rev-parse HEAD</c> for the commit, the <c>origin</c> remote for the repository, and the
        /// gitlink at <see cref="FrameworkSubmodulePath"/> for the framework commit. A value git can't supply stays empty
        /// (or null for the framework commit), so a record is still written outside a git checkout.
        /// </summary>
        /// <param name="directory">The directory to ask git in.</param>
        /// <param name="repo">The repository, or null to ask git.</param>
        /// <param name="commit">The commit, or null to ask git.</param>
        /// <param name="frameworkCommit">The framework commit, or null to ask git.</param>
        /// <returns>The identity.</returns>
        public static TestRunIdentity Resolve(string directory, string? repo, string? commit, string? frameworkCommit)
        {
            string resolvedRepo = !string.IsNullOrWhiteSpace(repo) ? repo.Trim() : RepoFromRemote(Git(directory, "remote get-url origin"));
            string resolvedCommit = !string.IsNullOrWhiteSpace(commit) ? commit.Trim() : Git(directory, "rev-parse HEAD");
            string? resolvedFramework = !string.IsNullOrWhiteSpace(frameworkCommit)
                ? frameworkCommit.Trim()
                : NullIfEmpty(Git(directory, $"rev-parse HEAD:{FrameworkSubmodulePath}"));
            return new TestRunIdentity(resolvedRepo, resolvedCommit, resolvedFramework);
        }

        /// <summary>
        /// Reads <c>owner/name</c> from a GitHub remote URL in its https or ssh form (<c>https://github.com/o/n.git</c>,
        /// <c>git@github.com:o/n.git</c>), dropping a <c>.git</c> suffix. Returns empty for anything it can't read, and
        /// never returns credentials embedded in an https URL.
        /// </summary>
        /// <param name="remoteUrl">The remote URL.</param>
        /// <returns>The repository, or empty.</returns>
        public static string RepoFromRemote(string? remoteUrl)
        {
            string url = (remoteUrl ?? string.Empty).Trim().TrimEnd('/');
            if (url.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            {
                url = url.Substring(0, url.Length - 4);
            }
            string[] parts = url.Replace(':', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                return string.Empty;
            }
            string owner = parts[parts.Length - 2];
            string name = parts[parts.Length - 1];
            // A host ("github.com") or a userinfo part ("token@github.com") in the owner slot means the URL had no owner.
            return owner.Contains('.') || owner.Contains('@') || name.Contains('@') ? string.Empty : $"{owner}/{name}";
        }

        private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

        private static string Git(string directory, string arguments)
        {
            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo("git", arguments)
                {
                    WorkingDirectory = Directory.Exists(directory) ? directory : Environment.CurrentDirectory,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using Process process = Process.Start(startInfo)!;
                string output = process.StandardOutput.ReadToEnd();
                process.StandardError.ReadToEnd();
                process.WaitForExit();
                return process.ExitCode == 0 ? output.Trim() : string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }
    }
}
