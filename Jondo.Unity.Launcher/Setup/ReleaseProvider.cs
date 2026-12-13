namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>The API dialect used to read an installation's release repository.</summary>
    internal enum ReleaseProvider
    {
        /// <summary>GitHub's REST API.</summary>
        GitHub,

        /// <summary>Gitea's REST API.</summary>
        Gitea,

        /// <summary>GitLab v4, including other servers that implement its API.</summary>
        GitLab,
    }
}
