using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CnetPanel.Supervisor.Daemon.Data.Migrations;

[DbContext(typeof(NetPanelDbContext))]
public partial class NetPanelDbContextModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "10.0.9");

        modelBuilder.Entity("CnetPanel.Supervisor.Daemon.Data.SchemaMetadata", metadata =>
        {
            metadata.Property<int>("Id")
                .ValueGeneratedOnAdd()
                .HasColumnType("INTEGER");
            metadata.Property<DateTimeOffset>("CreatedAtUtc")
                .HasColumnType("TEXT");
            metadata.HasKey("Id");
            metadata.ToTable("SchemaMetadata");
        });
    }
}
