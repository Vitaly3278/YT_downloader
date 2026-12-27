using System;
using System.Collections.Generic;
using NAudio.Wave;
using YoutubeDownloader.Infrastructure.Logging;

namespace YoutubeDownloader.App.Services;

/// <summary>
/// Real-time spectrum of what is actually playing through the default output device.
/// WASAPI loopback capture -> mono float samples -> Hann window -> FFT -> 48 log-spaced bands.
/// </summary>
public sealed class AudioSpectrumAnalyzer : IDisposable
{
    public const int BandCount = 48;
    private const int FftSize = 2048;
    private readonly object _gate = new();
    private readonly List<float> _pending = new(FftSize * 2);
    private readonly double[] _bands = new double[BandCount];
    private readonly double[] _window = new double[FftSize];
    private WasapiLoopbackCapture? _capture;
    private bool _disposed;
    private double _peakHz;

    public AudioSpectrumAnalyzer()
    {
        for (var i = 0; i < FftSize; i++)
        {
            _window[i] = 0.5 * (1 - Math.Cos(2 * Math.PI * i / (FftSize - 1)));
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _capture is not null)
            {
                return;
            }
        }

        try
        {
            var capture = new WasapiLoopbackCapture();
            capture.DataAvailable += OnDataAvailable;
            capture.RecordingStopped += OnRecordingStopped;
            AppLog.Info($"Spectrum capture: {capture.WaveFormat.Encoding}, {capture.WaveFormat.BitsPerSample}-bit, {capture.WaveFormat.SampleRate} Hz, {capture.WaveFormat.Channels} ch.");
            lock (_gate)
            {
                _pending.Clear();
                Array.Clear(_bands, 0, _bands.Length);
                _peakHz = 0;
                _capture = capture;
            }

            capture.StartRecording();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Spectrum analyzer could not start: " + ex.Message);
            lock (_gate)
            {
                _capture = null;
            }
        }
    }

    public void Stop()
    {
        WasapiLoopbackCapture? capture;
        lock (_gate)
        {
            capture = _capture;
            _capture = null;
            _pending.Clear();
            Array.Clear(_bands, 0, _bands.Length);
            _peakHz = 0;
        }

        if (capture is null)
        {
            return;
        }

        try
        {
            capture.DataAvailable -= OnDataAvailable;
            capture.RecordingStopped -= OnRecordingStopped;
            capture.StopRecording();
            capture.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Spectrum analyzer stop failed: " + ex.Message);
        }
    }

    public double[] GetBands()
    {
        lock (_gate)
        {
            return (double[])_bands.Clone();
        }
    }

    public double PeakHz
    {
        get
        {
            lock (_gate)
            {
                return _peakHz;
            }
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is not null)
        {
            AppLog.Warn("Spectrum capture stopped with an error: " + e.Exception.Message);
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        try
        {
            if (sender is not WasapiLoopbackCapture capture || e.BytesRecorded <= 0)
            {
                return;
            }

            var format = capture.WaveFormat;
            var channels = Math.Max(1, format.Channels);
            var bytesPerSample = Math.Max(1, format.BitsPerSample / 8);
            var floatSamples = format.Encoding == WaveFormatEncoding.IeeeFloat;
            var frames = e.BytesRecorded / (bytesPerSample * channels);
            if (frames <= 0)
            {
                return;
            }

            lock (_gate)
            {
                if (_capture is null)
                {
                    return;
                }

                for (var i = 0; i < frames; i++)
                {
                    var sum = 0f;
                    for (var c = 0; c < channels; c++)
                    {
                        var offset = (i * channels + c) * bytesPerSample;
                        sum += ReadSample(e.Buffer, offset, bytesPerSample, floatSamples);
                    }

                    _pending.Add(sum / channels);
                }

                if (_pending.Count < FftSize)
                {
                    return;
                }

                var frame = new float[FftSize];
                _pending.CopyTo(_pending.Count - FftSize, frame, 0, FftSize);
                _pending.Clear();
                ComputeSpectrum(frame, format.SampleRate);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Spectrum analysis failed: " + ex.Message);
        }
    }

    private void ComputeSpectrum(float[] frame, int sampleRate)
    {
        var re = new double[FftSize];
        var im = new double[FftSize];
        var mean = 0.0;
        for (var i = 0; i < FftSize; i++)
        {
            mean += frame[i];
        }

        mean /= FftSize;
        for (var i = 0; i < FftSize; i++)
        {
            re[i] = (frame[i] - mean) * _window[i];
        }

        Fft(re, im);

        var maxFrequency = Math.Min(18000, sampleRate / 2.0 * 0.95);
        var bestBand = -1;
        var bestLevel = 0.07;
        for (var b = 0; b < BandCount; b++)
        {
            var f0 = 40 * Math.Pow(maxFrequency / 40.0, b / (double)BandCount);
            var f1 = 40 * Math.Pow(maxFrequency / 40.0, (b + 1) / (double)BandCount);
            var k0 = Math.Max(1, (int)(f0 * FftSize / sampleRate));
            var k1 = Math.Max(k0 + 1, (int)(f1 * FftSize / sampleRate));
            k1 = Math.Min(k1, FftSize / 2);
            var sumSquares = 0.0;
            var count = 0;
            for (var k = k0; k < k1; k++)
            {
                sumSquares += re[k] * re[k] + im[k] * im[k];
                count++;
            }

            var amplitude = count > 0 ? Math.Sqrt(sumSquares / count) * 2.0 / FftSize : 0;
            var db = 20 * Math.Log10(amplitude + 1e-9);
            var level = Math.Clamp((db + 60) / 50.0, 0, 1);
            _bands[b] = Math.Max(level, _bands[b] * 0.76);
            if (b >= 9 && level > bestLevel)
            {
                bestLevel = level;
                bestBand = b;
            }
        }

        if (bestBand >= 0)
        {
            var bandStart = 40 * Math.Pow(maxFrequency / 40.0, bestBand / (double)BandCount);
            var bandEnd = 40 * Math.Pow(maxFrequency / 40.0, (bestBand + 1) / (double)BandCount);
            var binStart = Math.Max(1, (int)(bandStart * FftSize / sampleRate));
            var binEnd = Math.Min(FftSize / 2, Math.Max(binStart + 1, (int)(bandEnd * FftSize / sampleRate)));
            var bestBin = binStart;
            var bestMagnitude = -1.0;
            for (var k = binStart; k < binEnd; k++)
            {
                var magnitude = re[k] * re[k] + im[k] * im[k];
                if (magnitude > bestMagnitude)
                {
                    bestMagnitude = magnitude;
                    bestBin = k;
                }
            }

            _peakHz = bestBin * sampleRate / (double)FftSize;
        }
        else
        {
            _peakHz = 0;
        }
    }

    private static float ReadSample(byte[] buffer, int offset, int bytesPerSample, bool floatSamples)
    {
        if (floatSamples)
        {
            return bytesPerSample >= 4 ? BitConverter.ToSingle(buffer, offset) : 0f;
        }

        return bytesPerSample switch
        {
            4 => BitConverter.ToInt32(buffer, offset) / 2147483648f,
            3 => ((buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16)) << 8 >> 8) / 8388608f,
            2 => BitConverter.ToInt16(buffer, offset) / 32768f,
            1 => (buffer[offset] - 128) / 128f,
            _ => 0f,
        };
    }

    private static void Fft(double[] re, double[] im)
    {
        var n = re.Length;
        var j = 0;
        for (var i = 1; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (var len = 2; len <= n; len <<= 1)
        {
            var angle = -2 * Math.PI / len;
            var wLenRe = Math.Cos(angle);
            var wLenIm = Math.Sin(angle);
            for (var i = 0; i < n; i += len)
            {
                var wRe = 1.0;
                var wIm = 0.0;
                for (var k = 0; k < len / 2; k++)
                {
                    var u = i + k;
                    var v = u + len / 2;
                    var tRe = re[v] * wRe - im[v] * wIm;
                    var tIm = re[v] * wIm + im[v] * wRe;
                    re[v] = re[u] - tRe;
                    im[v] = im[u] - tIm;
                    re[u] += tRe;
                    im[u] += tIm;
                    var nextRe = wRe * wLenRe - wIm * wLenIm;
                    wIm = wRe * wLenIm + wIm * wLenRe;
                    wRe = nextRe;
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Stop();
    }
}
