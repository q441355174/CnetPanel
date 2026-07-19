using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.EntityFrameworkCore;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed class ArtifactInspectionService(
    IDbContextFactory<NetPanelDbContext> contextFactory,
    ArtifactInspector artifactInspector)
{
    public async Task<ArtifactInspection> InspectAsync(Guid appId, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var app = await context.Apps.SingleOrDefaultAsync(candidate => candidate.Id == appId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException("Application was not found.");
        var inspection = await artifactInspector.InspectAsync(app.ExecPath, cancellationToken).ConfigureAwait(false);
        if (inspection.IsRunnable)
        {
            app.ArtifactMode = inspection.PublishMode.ToString();
            app.ArtifactRid = inspection.RuntimeIdentifier;
            app.ArtifactTfm = inspection.TargetFramework;
            app.ArtifactArch = inspection.Architecture;
            app.ArtifactInspectedAtUtc = DateTimeOffset.UtcNow;
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return inspection;
    }
}
