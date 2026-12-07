using System.Diagnostics;
using Npgsql;

namespace PayrollManagementSystem.Services;

// Creates database backups with pg_dump (custom format, restorable with pg_restore).
public sealed class PgBackupTool
{
    private readonly NpgsqlConnectionStringBuilder _cs;
    private readonly string _pgDump;

    public PgBackupTool(IConfiguration config, IWebHostEnvironment env)
    {
        _cs = new NpgsqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection") ?? "");

        string configured = config["Backup:PgDumpPath"] ?? "";
        _pgDump = string.IsNullOrWhiteSpace(configured) ? "pg_dump" : configured.Trim();

        Folder = Path.Combine(env.ContentRootPath, "Backups");
    }

    public string Folder { get; }

    public string DatabaseLabel => $"{_cs.Database} on {_cs.Host}:{_cs.Port}";

    // Returns null when the backup was created, or an error message.
    public async Task<string?> DumpAsync(string fileName, CancellationToken token = default)
    {
        Directory.CreateDirectory(Folder);

        string finalPath = Path.Combine(Folder, fileName);
        string partPath = finalPath + ".part";

        var info = new ProcessStartInfo
        {
            FileName = _pgDump,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };

        foreach (string argument in new[]
        {
            "--format=custom", "--no-owner", "--no-privileges",
            "--host", _cs.Host ?? "localhost",
            "--port", _cs.Port.ToString(),
            "--username", _cs.Username ?? "",
            "--dbname", _cs.Database ?? "",
            "--file", partPath
        })
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment["PGPASSWORD"] = _cs.Password ?? "";

        try
        {
            using var process = Process.Start(info) ?? throw new InvalidOperationException("pg_dump did not start.");

            Task<string> errors = process.StandardError.ReadToEndAsync();
            Task<string> output = process.StandardOutput.ReadToEndAsync();

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));

            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (Exception) { }
                DeletePart(partPath);
                return "The backup took too long and was stopped.";
            }

            string errorText = (await errors).Trim();
            await output;

            if (process.ExitCode != 0)
            {
                DeletePart(partPath);
                return "pg_dump failed: " + (errorText.Length > 300 ? errorText.Substring(0, 300) : errorText);
            }

            File.Move(partPath, finalPath, overwrite: false);
            return null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "pg_dump was not found. Add the PostgreSQL bin folder to PATH, or set Backup:PgDumpPath in appsettings.json.";
        }
        catch (Exception ex)
        {
            DeletePart(partPath);
            return "The backup could not be created: " + ex.Message;
        }
    }

    private static void DeletePart(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception)
        {
        }
    }
}