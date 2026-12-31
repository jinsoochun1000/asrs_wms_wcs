using AsrsDemo.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore.Design;

namespace AsrsDemo.Infrastructure.Persistence;

/// <summary>dotnet ef 명령 전용. 운영 DB를 건드리지 않도록 임시 폴더를 가리킨다.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AsrsDbContext>
{
    public AsrsDbContext CreateDbContext(string[] args) =>
        AsrsDatabase.CreateContext(new AppPaths(Path.Combine(Path.GetTempPath(), "AsrsDemo.DesignTime")));
}
