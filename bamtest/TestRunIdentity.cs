using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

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
        /// How long one git call may take before it is abandoned and treated as having no answer. The tests have already
        /// finished by then, so a hung git (a lock, a network file system) must not hang the run.
        /// </summary>
        public static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(15);

        private static readonly Regex RepoPart = new Regex(@"^[A-Za-z0-9_.\-]+$", RegexOptions.Compiled);

        /// <summary>
        /// The directory to ask git about: the tested code's location when bamtest was told where it is (the
        /// <c>--sln</c> file's directory, else <c>--dir</c>, else <c>--assemblyDir</c>), and the current directory only
        /// otherwise. A run started from another checkout (for example a domain's <c>.bam/submodules/bamtk</c>) then names
        /// the tested repository and commit, not the directory it was started from.
        /// </summary>
        /// <param name="slnPath">The <c>--sln</c> value, or null.</param>
        /// <param name="dirPath">The <c>--dir</c> value, or null.</param>
        /// <param name="assemblyDir">The <c>--assemblyDir</c> value, or null.</param>
        /// <param name="currentDirectory">The current directory.</param>
        /// <returns>The full path of the directory to ask git in.</returns>
        public static string IdentityDirectory(string? slnPath, string? dirPath, string? assemblyDir, string currentDirectory)
        {
            if (!string.IsNullOrWhiteSpace(slnPath))
            {
                string? slnDirectory = Path.GetDirectoryName(Path.GetFullPath(slnPath));
                if (!string.IsNullOrEmpty(slnDirectory))
                {
                    return slnDirectory;
                }
            }
            if (!string.IsNullOrWhiteSpace(dirPath))
            {
                return Path.GetFullPath(dirPath);
            }
            if (!string.IsNullOrWhiteSpace(assemblyDir))
            {
                return Path.GetFullPath(assemblyDir);
            }
            return Path.GetFullPath(currentDirectory);
        }

        /// <summary>
        /// The identity as one line for a CI log: <c>owner/name@commit</c>, plus the framework commit when there is one.
        /// </summary>
        /// <returns>The line.</returns>
        public string Describe()
        {
            string repo = Repo.Length == 0 ? "<unknown repo>" : Repo;
            string commit = Commit.Length == 0 ? "<unknown commit>" : Commit;
            return FrameworkCommit is null ? $"{repo}@{commit}" : $"{repo}@{commit} (bamtk {FrameworkCommit})";
        }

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
        /// Reads <c>owner/name</c> from a remote URL in its http(s), ssh or scp form (<c>https://github.com/o/n.git</c>,
        /// <c>git@github.com:o/n.git</c>), dropping a query, fragment and <c>.git</c> suffix. Returns empty for anything
        /// else (a local path or <c>file://</c> remote) and for any owner or name outside <c>[A-Za-z0-9_.-]</c>, so it never
        /// returns credentials from user info or a query string.
        /// </summary>
        /// <param name="remoteUrl">The remote URL.</param>
        /// <returns>The repository, or empty.</returns>
        public static string RepoFromRemote(string? remoteUrl)
        {
            string url = (remoteUrl ?? string.Empty).Trim();
            int cut = url.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0)
            {
                url = url.Substring(0, cut);
            }
            url = url.TrimEnd('/');
            bool web = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase);
            bool scp = !url.Contains("://", StringComparison.Ordinal) && Regex.IsMatch(url, @"^[^/\s]+@[^/:\s]+:");
            if (!web && !scp)
            {
                return string.Empty;
            }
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
            // A host ("github.com") or a userinfo part ("token@github.com") in the owner slot means the URL had no owner;
            // anything outside GitHub's name characters is refused, so no credential or query text can come through.
            return owner.Contains('.') || !RepoPart.IsMatch(owner) || !RepoPart.IsMatch(name) ? string.Empty : $"{owner}/{name}";
        }

        private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

        private static string Git(string directory, string arguments)
        {
            // A missing directory (a typo in --sln or --dir) has no answer: asking git in the current directory instead
            // would name whatever checkout bamtest was started from.
            if (!Directory.Exists(directory))
            {
                return string.Empty;
            }
            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo("git", arguments)
                {
                    WorkingDirectory = directory,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using Process process = Process.Start(startInfo)!;
                // Read both streams at once so neither pipe can fill and block git, and give up after GitTimeout.
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                Task<string> error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(GitTimeout))
                {
                    try
                    {
                        process.Kill(true);
                    }
                    catch (InvalidOperationException)
                    {
                    }
                    return string.Empty;
                }
                process.WaitForExit();
                Task.WaitAll(new Task[] { output, error }, GitTimeout);
                return process.ExitCode == 0 && output.IsCompletedSuccessfully ? output.Result.Trim() : string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }
    }
}
