using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Microsoft.Terminal.Wpf;
using SessionDeck.Core;

namespace SessionDeck.App.Native;

/// <summary>Joins a Claude process with the control that draws it. It stays alive even with no control attached.</summary>
internal sealed partial class ChatTerminal : ITerminalConnection
{
    private const int MaxPending = 1 << 20;

    private readonly PseudoConsole _console;
    private readonly Channel<string> _input = Channel.CreateUnbounded<string>(new() { SingleReader = true });
    private readonly StringBuilder _pending = new();
    private readonly object _gate = new();
    private string _tail = "";
    private bool _attached;
    private (uint Rows, uint Columns) _size;
    private readonly Timer _resize;

    public event EventHandler<TerminalOutputEventArgs>? TerminalOutput;
    public event Action<ChatTerminal, int>? Exited;

    public int ProcessId => _console.ProcessId;
    public DateTime StartedAt { get; } = DateTime.UtcNow;

    public ChatTerminal(string executable, IReadOnlyList<string> arguments, string folder)
    {
        // The engine is the one in Windows Terminal, and this is how Claude learns what the terminal can do.
        var extra = new Dictionary<string, string> { ["WT_SESSION"] = Guid.NewGuid().ToString(), ["COLORTERM"] = "truecolor" };
        _console = PseudoConsole.Start(LaunchCommand.Quote(arguments.Prepend(executable)), folder,
            LaunchCommand.IsInheritedSessionVariable, extra, 120, 32);
        _resize = new Timer(_ => _console.Resize((int)_size.Columns, (int)_size.Rows));
        var reading = Task.Factory.StartNew(ReadLoop, TaskCreationOptions.LongRunning);
        _ = Task.Run(WriteLoop);
        _ = WatchExit(reading);
    }

    /// <summary>Last lines of text, to explain why a chat closed.</summary>
    public string LastOutput
    {
        get
        {
            var text = EscapeSequences().Replace(_tail, " ");
            return Transcript.OneLine(new string(text.Where(c => !char.IsControl(c) || c is '\n').ToArray()), 300);
        }
    }

    void ITerminalConnection.Start()
    {
        lock (_gate)
        {
            _attached = true;
            if (_pending.Length > 0) TerminalOutput?.Invoke(this, new TerminalOutputEventArgs(_pending.ToString()));
            _pending.Clear();
        }
    }

    public void Detach()
    {
        lock (_gate) _attached = false;
    }

    public void WriteInput(string data) => _input.Writer.TryWrite(data);

    /// <summary>Sends text to the control as if the process had written it.</summary>
    public void Display(string text)
    {
        lock (_gate)
            if (_attached) TerminalOutput?.Invoke(this, new TerminalOutputEventArgs(text));
    }

    public void Paste(string text)
    {
        var clean = text.Replace("\r\n", "\r").Replace('\n', '\r').Replace("\x1b", "");
        WriteInput($"\x1b[200~{clean}\x1b[201~");
    }

    public void Resize(uint rows, uint columns)
    {
        if (rows == 0 || columns == 0 || _size == (rows, columns)) return;
        _size = (rows, columns);
        // Dragging an edge produces dozens of sizes: Claude only needs to redraw for the last one.
        _resize.Change(90, Timeout.Infinite);
    }

    void ITerminalConnection.Close() { }

    public async Task CloseAsync(TimeSpan patience)
    {
        await Task.Run(_console.CloseConsole);
        if (await Task.WhenAny(_console.Exited, Task.Delay(patience)) != _console.Exited) _console.Kill();
    }

    private void ReadLoop()
    {
        var bytes = new byte[16 * 1024];
        var chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
        var decoder = Encoding.UTF8.GetDecoder();
        try
        {
            while (_console.Output.Read(bytes) is > 0 and var read)
            {
                var count = decoder.GetChars(bytes, 0, read, chars, 0);
                if (count == 0) continue;
                var text = new string(chars, 0, count);
                var tail = _tail + text;
                _tail = tail.Length > 4000 ? tail[^4000..] : tail;
                lock (_gate)
                {
                    if (_attached) TerminalOutput?.Invoke(this, new TerminalOutputEventArgs(text));
                    else
                    {
                        _pending.Append(text);
                        if (_pending.Length > MaxPending) _pending.Remove(0, _pending.Length - MaxPending);
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
    }

    private async Task WriteLoop()
    {
        try
        {
            await foreach (var text in _input.Reader.ReadAllAsync())
                await _console.Input.WriteAsync(Encoding.UTF8.GetBytes(text));
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
    }

    private async Task WatchExit(Task reading)
    {
        var code = await _console.Exited;
        await Task.Run(_console.CloseConsole);
        await Task.WhenAny(reading, Task.Delay(2000));
        _resize.Dispose();
        _input.Writer.TryComplete();
        _console.Input.Dispose();
        _console.Output.Dispose();
        Exited?.Invoke(this, code);
    }

    [GeneratedRegex(@"\x1b(\[[0-?]*[ -/]*[@-~]|\][^\x07\x1b]*(\x07|\x1b\\)|[PX^_].*?\x1b\\|.)", RegexOptions.Singleline)]
    private static partial Regex EscapeSequences();
}
