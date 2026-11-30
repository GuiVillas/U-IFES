namespace Urna.Admin.Infrastructure;

/// <summary>Opções de linha de comando: <c>--data &lt;pasta&gt;</c>, <c>--idle-seconds N</c> e <c>--dev</c> (ferramentas de desenvolvimento, como o simulador de urna).</summary>
public sealed class StartupOptions
{
    public string DataDirectory { get; private set; } = DataLocation.DefaultDirectory;

    public bool Dev { get; private set; }

    public TimeSpan IdleTimeout { get; private set; } = TimeSpan.FromMinutes(10);

    public static StartupOptions Parse(string[] args)
    {
        var options = new StartupOptions();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--data" && i + 1 < args.Length)
            {
                options.DataDirectory = Path.GetFullPath(args[++i]);
            }
            else if (args[i] == "--dev")
            {
                options.Dev = true;
            }
            else if (args[i] == "--idle-seconds" && i + 1 < args.Length
                     && int.TryParse(args[++i], out int seconds) && seconds > 0)
            {
                options.IdleTimeout = TimeSpan.FromSeconds(seconds);
            }
        }

        return options;
    }
}
