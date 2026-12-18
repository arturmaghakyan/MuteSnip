using MuteSnip.Cli;
using MuteSnip.Mcp;

namespace MuteSnip;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var parsed = CliCommandParser.Parse(args);

        if (parsed.Kind == CliCommandKind.Gui)
        {
            var app = new App();
            app.InitializeComponent();
            return app.Run();
        }

        if (parsed.Kind == CliCommandKind.Mcp)
        {
            return McpStdioServer.RunStdio();
        }

        return CliRunner.Run(parsed);
    }
}
