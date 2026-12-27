using System.Text;

namespace YoutubeDownloader.Tests;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        return TestRunner.Run(args);
    }
}

