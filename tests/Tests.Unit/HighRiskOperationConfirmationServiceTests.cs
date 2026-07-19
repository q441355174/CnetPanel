using CnetPanel.Supervisor.Daemon.Control;
using Netpanel;

namespace Tests.Unit;

public sealed class HighRiskOperationConfirmationServiceTests
{
    [Fact]
    public void Consume_AllowsMatchingTokenOnlyOnce()
    {
        var service = new HighRiskOperationConfirmationService(TimeProvider.System);
        var confirmation = service.Issue(HighRiskOperation.RestoreDatabase, "/var/backups/netpanel.db");

        service.Consume(HighRiskOperation.RestoreDatabase, "/var/backups/netpanel.db", confirmation.Token);

        Assert.Throws<HighRiskConfirmationRequiredException>(() =>
            service.Consume(HighRiskOperation.RestoreDatabase, "/var/backups/netpanel.db", confirmation.Token));
    }

    [Fact]
    public void Consume_RejectsDifferentOperationOrTarget()
    {
        var service = new HighRiskOperationConfirmationService(TimeProvider.System);
        var operationConfirmation = service.Issue(HighRiskOperation.RestoreDatabase, "/var/backups/netpanel.db");
        var targetConfirmation = service.Issue(HighRiskOperation.RestoreDatabase, "/var/backups/netpanel.db");

        Assert.Throws<HighRiskConfirmationRequiredException>(() =>
            service.Consume(HighRiskOperation.RollbackDeployment, "/var/backups/netpanel.db", operationConfirmation.Token));
        Assert.Throws<HighRiskConfirmationRequiredException>(() =>
            service.Consume(HighRiskOperation.RestoreDatabase, "/var/backups/other.db", targetConfirmation.Token));
    }

    [Fact]
    public void Consume_RejectsExpiredToken()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var service = new HighRiskOperationConfirmationService(clock);
        var confirmation = service.Issue(HighRiskOperation.InstallDotnet, "AspnetcoreRuntime:10.0:Script");
        clock.Advance(TimeSpan.FromMinutes(3));

        Assert.Throws<HighRiskConfirmationRequiredException>(() =>
            service.Consume(HighRiskOperation.InstallDotnet, "AspnetcoreRuntime:10.0:Script", confirmation.Token));
    }

    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset current = now;

        public override DateTimeOffset GetUtcNow() => current;

        public void Advance(TimeSpan duration) => current = current.Add(duration);
    }
}
