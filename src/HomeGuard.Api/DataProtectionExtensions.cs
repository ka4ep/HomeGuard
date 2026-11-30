using Microsoft.AspNetCore.DataProtection;

namespace HomeGuard.Api;

internal static class DataProtectionExtensions
{
    /// <summary>
    /// Config key (env <c>DataProtection__KeysPath</c>) for the directory that holds the
    /// Data Protection key ring.
    /// </summary>
    internal const string KeysPathKey = "DataProtection:KeysPath";

    /// <summary>
    /// Persists the Data Protection key ring when <see cref="KeysPathKey"/> is set.
    /// </summary>
    /// <remarks>
    /// The <c>hg_session</c> cookie is encrypted with a key from this ring. By default the
    /// ring lives under the user profile, which inside a container is the writable layer:
    /// recreating the container (every <c>up -d --build</c>) generates new keys, and every
    /// signed-in family member is logged out. The container image points this at the
    /// <c>/app/data</c> volume. Unset (local development) keeps the framework default, so
    /// nothing changes there.
    /// <para>
    /// A missing or unwritable directory throws here, during startup, rather than
    /// silently falling back to a ring that would be lost on the next restart.
    /// </para>
    /// <para>
    /// The keys are stored unencrypted at rest (no DPAPI/certificate on Linux), next to
    /// the SQLite database in the same volume. Treat that volume as secret.
    /// </para>
    /// </remarks>
    internal static IServiceCollection AddHomeGuardDataProtection(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var keysPath = configuration[KeysPathKey];
        if (string.IsNullOrWhiteSpace(keysPath))
            return services;

        var keysDir = Directory.CreateDirectory(keysPath);

        services.AddDataProtection()
            // Pin the isolation discriminator: the default is derived from the content root
            // path, so moving the app directory would silently invalidate the ring.
            .SetApplicationName("HomeGuard")
            .PersistKeysToFileSystem(keysDir);

        return services;
    }
}
