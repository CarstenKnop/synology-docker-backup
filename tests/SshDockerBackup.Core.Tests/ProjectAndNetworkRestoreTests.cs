using SshDockerBackup.Core.Backup;
using SshDockerBackup.Core.Models;
using Xunit;

namespace SshDockerBackup.Core.Tests;

/// <summary>
/// Container Manager's Build is "compose up" on the whole project. On a real restore it started a
/// PostgreSQL and a pgAdmin that had both been stopped at backup time, after the restore itself had
/// carefully left them stopped. A project with such a member must be registered but not built.
/// </summary>
public class ProjectBuildTests
{
    private static ContainerBackup Member(string name, string project, bool running) =>
        new() { Name = name, ComposeProject = project, WasRunning = running };

    private static BackupManifest Manifest(params ContainerBackup[] containers) =>
        new() { Containers = [.. containers] };

    [Fact]
    public void AProjectWithAStoppedMemberIsNotBuilt()
    {
        var db = Member("PostgreSQL", "postgresql", running: false);
        var admin = Member("pgAdmin", "postgresql", running: false);
        var manifest = Manifest(db, admin);

        var stopped = RestoreService.ProjectMembersLeftStopped(
            "postgresql", [db, admin], manifest, new RestoreOptions());

        Assert.Equal(["PostgreSQL", "pgAdmin"], stopped);
    }

    [Fact]
    public void AProjectThatWasFullyRunningIsBuilt()
    {
        var web = Member("gallerybridge", "gallery-bridge", running: true);
        var tunnel = Member("gallerybridge-tunnel", "gallery-bridge", running: true);
        var other = Member("PostgreSQL", "postgresql", running: false);

        var stopped = RestoreService.ProjectMembersLeftStopped(
            "gallery-bridge", [web, tunnel, other], Manifest(web, tunnel, other), new RestoreOptions());

        Assert.Empty(stopped);
    }

    /// <summary>Build would also create and start a service this restore was told to leave out.</summary>
    [Fact]
    public void AMemberLeftOutOfTheRestoreBlocksTheBuild()
    {
        var web = Member("app", "stack", running: true);
        var worker = Member("worker", "stack", running: true);

        var stopped = RestoreService.ProjectMembersLeftStopped(
            "stack", [web], Manifest(web, worker), new RestoreOptions());

        Assert.Equal(["worker"], stopped);
    }

    [Fact]
    public void WithoutPreserveRunStateEverythingStartsAnyway()
    {
        var db = Member("PostgreSQL", "postgresql", running: false);

        var stopped = RestoreService.ProjectMembersLeftStopped(
            "postgresql", [db], Manifest(db), new RestoreOptions { PreserveRunningState = false });

        Assert.Empty(stopped);
    }
}

/// <summary>
/// Networks a project's own compose file manages used to be left for compose to create, and came
/// back on whatever subnet Docker handed out next: 172.18 instead of 172.20 on a real restore.
/// They are now pre-created as they were, and compose only adopts them if its labels are on them.
/// </summary>
public class NetworkCreateCommandTests
{
    private static NetworkDefinition PostgresDefault() => new()
    {
        Name = "postgresql_default",
        Subnets = [new NetworkSubnet { Subnet = "172.20.0.0/16", Gateway = "172.20.0.1" }],
        Labels = new()
        {
            ["com.docker.compose.network"] = "default",
            ["com.docker.compose.project"] = "postgresql",
            ["owner"] = "me",
        },
    };

    [Fact]
    public void TheOriginalAddressingIsKept()
    {
        var command = RestoreService.BuildNetworkCreateCommand(PostgresDefault());

        Assert.Contains("--subnet '172.20.0.0/16'", command);
        Assert.Contains("--gateway '172.20.0.1'", command);
        Assert.EndsWith("'postgresql_default'", command);
    }

    [Fact]
    public void ForTheProjectsOwnComposeFileComposeLabelsAreKept()
    {
        var command = RestoreService.BuildNetworkCreateCommand(PostgresDefault(), keepComposeLabels: true);

        Assert.Contains("--label 'com.docker.compose.network=default'", command);
        Assert.Contains("--label 'com.docker.compose.project=postgresql'", command);
        Assert.Contains("--label 'owner=me'", command);
    }

    [Fact]
    public void ForAGeneratedComposeFileComposeLabelsAreDropped()
    {
        var command = RestoreService.BuildNetworkCreateCommand(PostgresDefault(), keepComposeLabels: false);

        Assert.DoesNotContain("com.docker.compose.", command);
        Assert.Contains("--label 'owner=me'", command);
    }
}
