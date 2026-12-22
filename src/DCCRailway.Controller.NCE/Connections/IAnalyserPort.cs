using System;
using System.IO;
using System.IO.Ports;

namespace DCCRailway.Controller.NCE.Connections;

/// <summary>The packet analyser's port: text in and out, nothing more.</summary>
public interface IAnalyserPort : IDisposable {
    /// <exception cref="IOException">the port cannot be opened.</exception>
    void Open();

    void Write(string text);

    /// <summary>What has arrived since the last call; <c>""</c> when nothing has.</summary>
    /// <exception cref="IOException">the port is gone.</exception>
    string ReadAvailable();
}

/// <summary>An <see cref="IAnalyserPort"/> on a serial port, 8 data bits, no parity, one stop bit.</summary>
public sealed class AnalyserSerialPort(string portName, int baud) : IAnalyserPort {
    private SerialPort? _port;

    public void Open() {
        var port = new SerialPort(portName, baud, Parity.None, 8, StopBits.One) { ReadTimeout = 500, WriteTimeout = 2000 };
        try {
            port.Open();
        } catch (Exception ex) when (ex is UnauthorizedAccessException or ArgumentException or InvalidOperationException) {
            port.Dispose();
            throw new IOException($"cannot open {portName}: {ex.Message}", ex);
        }
        _port = port;
    }

    public void Write(string text) => Port.Write(text);

    public string ReadAvailable() {
        var port = Port;
        try {
            return port.BytesToRead > 0 ? port.ReadExisting() : "";
        } catch (InvalidOperationException ex) {
            throw new IOException($"{portName} is gone: {ex.Message}", ex);
        }
    }

    private SerialPort Port => _port is { IsOpen: true } p ? p : throw new IOException($"{portName} is not open");

    public void Dispose() {
        var port = _port;
        _port = null;
        try {
            port?.Close();
        } catch (IOException) {
            // already gone
        }
        port?.Dispose();
    }
}
