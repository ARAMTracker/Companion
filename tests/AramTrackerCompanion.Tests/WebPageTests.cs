using System.ComponentModel;
using System.Diagnostics;

namespace AramTrackerCompanion.Tests;

// The window's page has tests of its own, in JavaScript (tests/web), for what it works out and draws by itself: the
// in-game panels, the shop's arithmetic and every augment's list. They run with Node's own test runner, so
// `dotnet test`, and with it every release, runs them too.
public class WebPageTests
{
    [Fact]
    public void The_pages_own_tests_pass()
    {
        var root = RepositoryRoot();
        var tests = Directory.GetFiles(Path.Combine(root, "tests", "web"), "*.test.mjs");
        Assert.NotEmpty(tests);

        var start = new ProcessStartInfo("node")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("--test");

        foreach (var test in tests)
        {
            start.ArgumentList.Add(test);
        }

        Process node;

        try
        {
            node = Process.Start(start) ?? throw new InvalidOperationException("node didn't start");
        }
        catch (Win32Exception)
        {
            Assert.Fail("The page's tests need Node.js: node on the PATH (https://nodejs.org).");
            return;
        }

        using (node)
        {
            var output = node.StandardOutput.ReadToEndAsync();
            var errors = node.StandardError.ReadToEndAsync();

            Assert.True(node.WaitForExit(TimeSpan.FromMinutes(2)), "The page's tests took longer than two minutes.");
            Assert.True(node.ExitCode == 0, $"The page's tests failed:\n{output.Result}\n{errors.Result}");
        }
    }

    // The folder with the solution in it, above the tests' build folder.
    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "AramTrackerCompanion.sln")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("The solution's folder isn't above " + AppContext.BaseDirectory);
    }
}
