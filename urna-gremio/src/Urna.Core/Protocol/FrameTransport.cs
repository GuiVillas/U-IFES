using System.Collections.Concurrent;
using System.Diagnostics;

namespace Urna.Core.Protocol;

/// <summary>O meio (Bluetooth, USB, memória nos testes) fechou ou caiu.</summary>
public sealed class TransportClosedException : Exception
{
    public TransportClosedException()
        : base("A conexão com a urna foi encerrada.")
    {
    }
}

/// <summary>Violação do protocolo: autenticação falhou, mensagem adulterada, repetida ou malformada.</summary>
public sealed class ProtocolException : Exception
{
    public ProtocolException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// O que o protocolo exige do meio de transporte: enviar e receber <b>quadros</b> (blocos de bytes com início e fim
/// bem definidos), em ordem e sem perdas. Bluetooth (RFCOMM) e USB entram na Fase 5 implementando esta interface.
/// </summary>
public interface IFrameTransport : IDisposable
{
    /// <summary>Envia um quadro. Lança <see cref="TransportClosedException"/> se a conexão caiu.</summary>
    void Send(byte[] frame);

    /// <summary>
    /// Espera um quadro por até <paramref name="timeout"/>. Devolve <c>null</c> se o tempo acabar;
    /// lança <see cref="TransportClosedException"/> se a conexão caiu e não há mais nada a ler.
    /// </summary>
    byte[]? Receive(TimeSpan timeout);
}

/// <summary>Dois pontos ligados na memória (testes e simulador): o que um envia, o outro recebe.</summary>
public sealed class InMemoryTransport : IFrameTransport
{
    private readonly BlockingCollection<byte[]> _incoming = new();
    private InMemoryTransport? _peer;
    private volatile bool _closed;

    private InMemoryTransport()
    {
    }

    public static (InMemoryTransport A, InMemoryTransport B) CreatePair()
    {
        var a = new InMemoryTransport();
        var b = new InMemoryTransport();
        a._peer = b;
        b._peer = a;
        return (a, b);
    }

    private bool PeerClosed => _peer?._closed ?? true;

    public void Send(byte[] frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (_closed || PeerClosed)
            throw new TransportClosedException();

        _peer!._incoming.Add((byte[])frame.Clone());
    }

    public byte[]? Receive(TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            if (_incoming.TryTake(out byte[]? frame, 20))
                return frame;

            if (_closed || PeerClosed)
            {
                if (_incoming.TryTake(out frame))
                    return frame;
                throw new TransportClosedException();
            }

            if (watch.Elapsed >= timeout)
                return null;
        }
    }

    public void Dispose() => _closed = true;
}

/// <summary>
/// Transporte de quadros sobre um fluxo de bytes (ex.: túnel USB via ADB forward), com prefixo de 4 bytes big-endian
/// indicando o tamanho de cada quadro.
/// </summary>
public sealed class StreamFrameTransport : IFrameTransport
{
    private readonly System.Net.Sockets.TcpClient _client;
    private readonly System.Net.Sockets.NetworkStream _stream;
    private readonly object _writeLock = new();
    private readonly object _readLock = new();
    private volatile bool _closed;

    public StreamFrameTransport(System.Net.Sockets.TcpClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _client.NoDelay = true;
        _stream = _client.GetStream();
    }

    public void Send(byte[] frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (_closed)
            throw new TransportClosedException();
        if (frame.Length == 0 || frame.Length > SecureChannel.MaxFrameLength)
            throw new ArgumentException("Quadro fora do limite permitido.");

        byte[] header = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, frame.Length);

        lock (_writeLock)
        {
            try
            {
                _stream.Write(header, 0, 4);
                _stream.Write(frame, 0, frame.Length);
                _stream.Flush();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or System.Net.Sockets.SocketException)
            {
                Dispose();
                throw new TransportClosedException();
            }
        }
    }

    public byte[]? Receive(TimeSpan timeout)
    {
        if (_closed)
            throw new TransportClosedException();

        lock (_readLock)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                while (!_client.Client.Poll(20_000, System.Net.Sockets.SelectMode.SelectRead))
                {
                    if (_closed)
                        throw new TransportClosedException();
                    if (watch.Elapsed >= timeout)
                        return null;
                }

                byte[] header = new byte[4];
                ReadExact(header, timeout);
                int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header);
                if (length <= 0 || length > SecureChannel.MaxFrameLength)
                {
                    Dispose();
                    throw new ProtocolException("Quadro com tamanho inválido recebido pelo meio.");
                }

                byte[] payload = new byte[length];
                ReadExact(payload, TimeSpan.FromSeconds(15));
                return payload;
            }
            catch (ProtocolException)
            {
                throw;
            }
            catch (TransportClosedException)
            {
                throw;
            }
            catch (Exception)
            {
                Dispose();
                throw new TransportClosedException();
            }
        }
    }

    private void ReadExact(byte[] buffer, TimeSpan timeout)
    {
        int offset = 0;
        _stream.ReadTimeout = Math.Max(500, (int)timeout.TotalMilliseconds);
        while (offset < buffer.Length)
        {
            int read = _stream.Read(buffer, offset, buffer.Length - offset);
            if (read <= 0)
            {
                Dispose();
                throw new TransportClosedException();
            }

            offset += read;
        }
    }

    public void Dispose()
    {
        if (_closed)
            return;
        _closed = true;
        try { _stream.Dispose(); } catch { }
        try { _client.Dispose(); } catch { }
    }
}

/// <summary>
/// Conecta à urna Android ligada por cabo USB usando o túnel local do ADB (<c>adb forward</c>).
/// Não usa rede externa nem Wi-Fi: trafega apenas pelo cabo USB via loopback (127.0.0.1).
/// </summary>
public static class UsbAdbConnector
{
    public const int DefaultPort = 28451;

    /// <summary>Configura o encaminhamento USB no ADB e abre o transporte de quadros com o tablet.</summary>
    public static IFrameTransport Connect(int port = DefaultPort)
    {
        SetupAdbForward(port);

        var client = new System.Net.Sockets.TcpClient();
        try
        {
            IAsyncResult ar = client.BeginConnect(System.Net.IPAddress.Loopback, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(4)))
            {
                client.Close();
                throw new InvalidOperationException("Tempo esgotado ao conectar pelo cabo USB. Verifique se o aplicativo da urna está aberto no tablet.");
            }

            client.EndConnect(ar);
            return new StreamFrameTransport(client);
        }
        catch (System.Net.Sockets.SocketException)
        {
            client.Dispose();
            throw new InvalidOperationException(
                "Não foi possível conectar à urna pelo cabo USB. Verifique se o tablet está conectado, com a Depuração USB ativa e o app da urna aberto.");
        }
    }

    private static void SetupAdbForward(int port)
    {
        string? adbPath = FindAdb();
        if (adbPath is null)
        {
            // Se o usuário já rodou adb forward por fora, ainda tentamos conectar direto na porta local.
            return;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = adbPath,
                Arguments = $"forward tcp:{port} tcp:{port}",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using Process? proc = Process.Start(psi);
            if (proc is not null)
            {
                proc.WaitForExit(4000);
                if (proc.ExitCode != 0)
                {
                    string err = proc.StandardError.ReadToEnd().Trim();
                    throw new InvalidOperationException(
                        "O ADB não encontrou o tablet no cabo USB" + (err.Length > 0 ? $" ({err})" : "") +
                        ". Conecte o cabo, ative a Depuração USB no tablet e autorize este computador.");
                }
            }
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception)
        {
            // Ignora falha ao invocar o executável e deixa a tentativa de conexão decidir.
        }
    }

    private static string? FindAdb()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string sdkAdb = Path.Combine(localAppData, "Android", "Sdk", "platform-tools", "adb.exe");
        if (File.Exists(sdkAdb))
            return sdkAdb;

        string? envSdk = Environment.GetEnvironmentVariable("ANDROID_HOME")
                      ?? Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT");
        if (!string.IsNullOrWhiteSpace(envSdk))
        {
            string candidate = Path.Combine(envSdk, "platform-tools", "adb.exe");
            if (File.Exists(candidate))
                return candidate;
        }

        return "adb";
    }
}
