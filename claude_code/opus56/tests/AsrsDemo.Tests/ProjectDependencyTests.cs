using System.Xml.Linq;

namespace AsrsDemo.Tests;

/// <summary>4장의 프로젝트 의존성 규칙을 검사한다.</summary>
public class ProjectDependencyTests
{
    [Theory]
    [InlineData("Domain")]
    [InlineData("Contracts", "Domain")]
    [InlineData("Infrastructure", "Domain", "Contracts")]
    [InlineData("Wms", "Domain", "Contracts", "Infrastructure")]
    [InlineData("Wcs", "Domain", "Contracts", "Infrastructure")]
    [InlineData("Simulator", "Domain", "Contracts")]
    public void Project_references_only_allowed_projects(string project, params string[] allowed)
    {
        var references = LoadProject(project)
            .Descendants("ProjectReference")
            .Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value).Replace("AsrsDemo.", ""));

        Assert.Empty(references.Except(allowed));
    }

    [Fact]
    public void Domain_has_no_package_dependency() =>
        Assert.Empty(LoadProject("Domain").Descendants("PackageReference"));

    private static XDocument LoadProject(string project)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AsrsDemo.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return XDocument.Load(Path.Combine(directory.FullName, "src", $"AsrsDemo.{project}", $"AsrsDemo.{project}.csproj"));
    }
}
