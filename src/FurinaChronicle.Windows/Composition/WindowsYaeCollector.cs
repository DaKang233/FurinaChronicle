// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.EmbeddedYae;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Services.Inventory;
using Microsoft.Win32.SafeHandles;

namespace FurinaChronicle.Windows.Composition;

public sealed class WindowsYaeCollector
{
    public const string Version = "5.9.3";
    public const string LibraryVersion = "5.6.1";
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static string CheckGame(string game, bool mainland)
    {
        try { game = WindowsGamePaths.RequireExecutable(game, mainland); }
        catch (InvalidDataException)
        {
            throw new InvalidDataException(AppLanguage.Text("The selected game client is missing or does not match the account region."));
        }
        string config = Path.Combine(Path.GetDirectoryName(game)!, "config.ini");
        string? version = File.Exists(config)
            ? File.ReadLines(config).FirstOrDefault(line => line.StartsWith("game_version=", StringComparison.Ordinal))?
                .Split('=', 2)[1].Trim()
            : null;
        if (version != "7.3.0")
            throw new InvalidDataException(AppLanguage.Text("Embedded Yae requires Genshin Impact 7.3.0."));
        return version;
    }

    public async Task<AchievementCapture> CollectAchievementsAsync(string game, bool mainland,
        CancellationToken cancellationToken)
    {
        string version = CheckGame(game, mainland);
        var capture = await RequestAsync(game, YaeRequest.Achievements, cancellationToken);
        return new(capture.Data, Version, version);
    }

    public IBagCaptureSource ForBag(string game) => new BagSource(game);

    private sealed class BagSource(string game) : IBagCaptureSource
    {
        public async Task<CapturedBag> CollectAsync(BagCollectionTarget target, CancellationToken token)
        {
            if (!target.IsValid) throw new InvalidOperationException();
            CheckGame(game, target.Account.RoleIdentity!.NaturalIdentity.GameBiz == GenshinGameRoleIdentity.MainlandGameBiz);
            var result = await RequestAsync(game, YaeRequest.Inventory, token);
            var inventory = await Task.Run(() => DecodeInventory(result.Data), token);
            return new(result.ReadAt, [], Inventory: inventory);
        }
    }

    internal static BagInventory DecodeInventory(ReadOnlySpan<byte> data)
    {
        try
        {
            var payload = EmbeddedBagPayload.Decode(data);
            if (payload.StoreType != 1 || payload.Count != payload.Entries.Length ||
                payload.Entries.Any(item => item is null || item.Quantity == 0)) throw InvalidResult();
            return new(payload.Entries.Select(BagInventory.ResolveInstance).ToArray());
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException) { throw InvalidResult(); }
    }

    private static async Task<(byte[] Data, DateTimeOffset ReadAt)> RequestAsync(string game, YaeRequest kind,
        CancellationToken cancellationToken)
    {
        if (!await Gate.WaitAsync(0, cancellationToken))
            throw new InvalidOperationException(AppLanguage.Text("Another Embedded Yae collection is in progress."));
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(15));
            var token = timeout.Token;
            Guid run = Guid.NewGuid();
            var start = CreateRequest(game, run, kind);
            using var pipe = new NamedPipeServerStream(EmbeddedYaeResponse.PipeName(run), PipeDirection.In, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);

            // Shell execution may block while Windows prompts for consent. Keep the UI thread available.
            using var process = await Task.Run(() => Process.Start(start), token) ?? throw InvalidResult();
            Task exit = process.WaitForExitAsync(token);
            Task connected = pipe.WaitForConnectionAsync(token);
            await Task.WhenAny(exit, connected);
            token.ThrowIfCancellationRequested();
            if (exit.IsCompleted && !connected.IsCompleted) throw Failed(process.ExitCode);
            await connected;
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint sender) || sender != process.Id)
                throw InvalidResult();
            byte[] data;
            try { data = await EmbeddedYaeResponse.ReadAsync(pipe, run, kind, token); }
            catch (InvalidDataException) { throw InvalidResult(); }
            DateTimeOffset readAt = TimeProvider.System.GetLocalNow();
            await exit;
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw Failed(process.ExitCode);
            return (data, readAt);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(AppLanguage.Text("The collection timed out. No data was saved."));
        }
        catch (Win32Exception)
        {
            throw new InvalidDataException(AppLanguage.Text("Embedded Yae could not start. Repair the Windows installation and try again."));
        }
        catch (IOException) { throw InvalidResult(); }
        finally { Gate.Release(); }
    }

    internal static ProcessStartInfo CreateRequest(string game, Guid run, YaeRequest kind)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "EmbeddedYae");
        var start = new ProcessStartInfo(Path.Combine(directory, "FurinaChronicle.Yae.exe"))
        {
            WorkingDirectory = directory,
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            Verb = "runas",
        };
        start.ArgumentList.Add(kind switch
        {
            YaeRequest.Inventory => "inventory",
            YaeRequest.Achievements => "achievements",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        });
        start.ArgumentList.Add(run.ToString("N"));
        start.ArgumentList.Add(WindowsGamePaths.RequireExecutable(game));
        return start;
    }

    private static InvalidDataException InvalidResult() =>
        new(AppLanguage.Text("Embedded Yae did not return a valid result for this request. No data was saved."));

    private static InvalidDataException Failed(int code) => code switch
    {
        30 => new(AppLanguage.Text("Check the game publisher and repair the Embedded Yae components.")),
        31 or 32 or 33 => new(AppLanguage.Text("Yae could not verify the inventory. No snapshot was saved.")),
        35 => new(AppLanguage.Text("Embedded Yae needs a newer version. Update FurinaChronicle.")),
        36 => new(AppLanguage.Text("Embedded Yae could not complete collection. Check the client and network, then try again.")),
        37 => new(AppLanguage.Text("Could not retrieve the Embedded Yae configuration. Check the network and try again.")),
        114514 => new(AppLanguage.Text("The game closed before collection was complete. No data was saved.")),
        302 => new(AppLanguage.Text("Another Embedded Yae collection is in progress.")),
        _ => InvalidResult(),
    };

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint processId);
}
