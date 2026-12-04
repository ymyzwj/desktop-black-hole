using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using DesktopBlackHole.Core.Assets;
using SharpGen.Runtime;
using Vortice.MediaFoundation;

namespace DesktopBlackHole.App;

/// <summary>
/// 用 Media Foundation 逐帧读 H.264。内存里只留当前这一帧，不把整段 1080p 解开。
/// 解码器跑在后台 MTA 线程上：WPF 界面线程是 STA，直接在上面建源读取器时 H.264 经常解不开，画面就停在静帧。
/// 打不开或解不出时返回 null，调用方继续用静帧。
/// </summary>
internal sealed class H264DiskReader : IDisposable
{
    private readonly Thread _thread;
    private readonly BlockingCollection<Action> _queue = new();
    private IMFSourceReader? _reader;
    private byte[] _pixels = [];
    private int _defaultStride;
    private int _decodedIndex = -1;
    private int _nextIndex;
    private bool _ended;
    private int _disposed;
    private static readonly object StartupGate = new();
    private static bool _started;

    private H264DiskReader()
    {
        _thread = new Thread(Pump)
        {
            IsBackground = true,
            Name = "AccretionDiskDecoder",
        };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public int Width { get; private set; }

    public int Height { get; private set; }

    public int FrameCount { get; private set; }

    public double FramesPerSecond { get; private set; } = 24;

    public int PackedStride => Width * 4;

    public byte[] Pixels => _pixels;

    public static H264DiskReader? TryOpen(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        var reader = new H264DiskReader();
        try
        {
            if (!reader.Invoke(() => reader.OpenOnThread(path), TimeSpan.FromSeconds(5)))
            {
                reader.Dispose();
                return null;
            }

            return reader;
        }
        catch (Exception)
        {
            reader.Dispose();
            return null;
        }
    }

    public bool TryAdvanceTo(int index)
    {
        if (_disposed != 0)
        {
            return false;
        }

        try
        {
            return Invoke(() => TryAdvanceOnThread(index), TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _queue.Add(() =>
            {
                try
                {
                    _reader?.Dispose();
                    _reader = null;
                }
                catch (Exception)
                {
                }
                finally
                {
                    done.TrySetResult(true);
                }
            });
            done.Task.Wait(TimeSpan.FromSeconds(1));
        }
        catch (Exception)
        {
        }

        _queue.CompleteAdding();
        if (Thread.CurrentThread != _thread)
        {
            _thread.Join(TimeSpan.FromSeconds(1));
        }
    }

    private bool OpenOnThread(string path)
    {
        EnsureStarted();
        using var attributes = MediaFactory.MFCreateAttributes(1);
        attributes.Set(SourceReaderAttributeKeys.EnableVideoProcessing, 1u);
        _reader = MediaFactory.MFCreateSourceReaderFromURL(path, attributes);
        return Configure();
    }

    private bool TryAdvanceOnThread(int index)
    {
        if (_reader is null || index < 0 || index >= FrameCount || _pixels.Length == 0)
        {
            return false;
        }

        if (index == _decodedIndex)
        {
            return true;
        }

        var guard = 0;
        if (index < _nextIndex || _ended)
        {
            if (!Rewind())
            {
                return false;
            }
        }

        while (_decodedIndex != index && guard++ < FrameCount + 8)
        {
            if (!ReadNext())
            {
                return _decodedIndex == index;
            }
        }

        return _decodedIndex == index;
    }

    private void Pump()
    {
        foreach (var work in _queue.GetConsumingEnumerable())
        {
            work();
        }
    }

    private T Invoke<T>(Func<T> func, TimeSpan timeout)
    {
        if (Thread.CurrentThread == _thread)
        {
            return func();
        }

        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try
            {
                done.TrySetResult(func());
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        });

        if (!done.Task.Wait(timeout))
        {
            throw new TimeoutException("吸积盘解码超时。");
        }

        return done.Task.GetAwaiter().GetResult();
    }

    private bool Configure()
    {
        if (_reader is null)
        {
            return false;
        }

        try
        {
            _reader.SetStreamSelection(SourceReaderIndex.FirstAudioStream, false);
        }
        catch (SharpGenException)
        {
            // 这条片没有音轨。
        }

        using (var native = _reader.GetNativeMediaType(SourceReaderIndex.FirstVideoStream, 0))
        {
            try
            {
                var packedRate = native.GetUInt64(MediaTypeAttributeKeys.FrameRate);
                var numerator = (uint)(packedRate >> 32);
                var denominator = (uint)(packedRate & 0xFFFFFFFF);
                if (numerator > 0 && denominator > 0)
                {
                    FramesPerSecond = numerator / (double)denominator;
                }
            }
            catch (SharpGenException)
            {
                FramesPerSecond = 24;
            }
        }

        if (FramesPerSecond < 1 || FramesPerSecond > 120 || double.IsNaN(FramesPerSecond))
        {
            FramesPerSecond = 24;
        }

        using (var output = MediaFactory.MFCreateMediaType())
        {
            output.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            output.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.Rgb32);
            _reader.SetCurrentMediaType(SourceReaderIndex.FirstVideoStream, output);
        }

        using (var current = _reader.GetCurrentMediaType(SourceReaderIndex.FirstVideoStream))
        {
            ReadFormat(current);
        }

        ulong duration = 0;
        try
        {
            duration = _reader.GetPresentationAttribute(
                SourceReaderIndex.MediaSource,
                new MediaAttributeKey<ulong>(PresentationDescriptionAttributeKeys.Duration));
        }
        catch (SharpGenException)
        {
            duration = 0;
        }

        var count = duration > 0
            ? (int)Math.Round(duration / 10_000_000d * FramesPerSecond)
            : Width == 1080 && Height == 1080 ? DiskLoopFraming.OfficialFrameCount : 1;
        if (count < 1 || count > 2000 || Width < 2 || Height < 2 || Width > 2048 || Height > 2048)
        {
            return false;
        }

        FrameCount = count;
        _pixels = new byte[Width * Height * 4];
        return true;
    }

    private void ReadFormat(IMFMediaType type)
    {
        var packed = type.GetUInt64(MediaTypeAttributeKeys.FrameSize);
        Width = (int)(packed >> 32);
        Height = (int)(packed & 0xFFFFFFFF);
        try
        {
            _defaultStride = unchecked((int)type.GetUInt32(MediaTypeAttributeKeys.DefaultStride));
        }
        catch (SharpGenException)
        {
            _defaultStride = Width * 4;
        }

        if (_defaultStride == 0)
        {
            _defaultStride = Width * 4;
        }
    }

    private bool ReadNext()
    {
        if (_reader is null || _ended)
        {
            return false;
        }

        for (var skip = 0; skip < 8; skip++)
        {
            var sample = _reader.ReadSample(
                SourceReaderIndex.FirstVideoStream,
                SourceReaderControlFlag.None,
                out _,
                out var flags,
                out _);
            if ((flags & SourceReaderFlag.CurrentMediaTypeChanged) != 0)
            {
                using var type = _reader.GetCurrentMediaType(SourceReaderIndex.FirstVideoStream);
                var previousWidth = Width;
                var previousHeight = Height;
                ReadFormat(type);
                if (Width != previousWidth || Height != previousHeight || _pixels.Length != Width * Height * 4)
                {
                    sample?.Dispose();
                    return false;
                }
            }

            if ((flags & SourceReaderFlag.EndOfStream) != 0)
            {
                sample?.Dispose();
                _ended = true;
                return false;
            }

            if (sample is null)
            {
                continue;
            }

            try
            {
                if (!CopySample(sample))
                {
                    return false;
                }
            }
            finally
            {
                sample.Dispose();
            }

            _decodedIndex = _nextIndex;
            _nextIndex++;
            return true;
        }

        return false;
    }

    private bool CopySample(IMFSample sample)
    {
        using var buffer = sample.ConvertToContiguousBuffer();
        buffer.Lock(out var pointer, out var maxLength, out var currentLength);
        try
        {
            var pitch = _defaultStride;
            var absPitch = Math.Abs(pitch);
            if (absPitch < Width * 4 || pointer == IntPtr.Zero)
            {
                return false;
            }

            var length = currentLength > 0 ? currentLength : maxLength;
            if (length > 0 && length < absPitch * (Height - 1) + Width * 4)
            {
                return false;
            }

            var packed = Width * 4;
            for (var y = 0; y < Height; y++)
            {
                // 负 stride 是自下而上，第一行视觉上在缓冲区末尾。
                var sourceY = pitch >= 0 ? y : Height - 1 - y;
                Marshal.Copy(IntPtr.Add(pointer, sourceY * absPitch), _pixels, y * packed, packed);
            }

            for (var i = 3; i < _pixels.Length; i += 4)
            {
                _pixels[i] = 255;
            }

            return true;
        }
        finally
        {
            buffer.Unlock();
        }
    }

    private bool Rewind()
    {
        if (_reader is null)
        {
            return false;
        }

        try
        {
            _reader.Flush(SourceReaderIndex.FirstVideoStream);
            _reader.SetCurrentPosition(0);
            _decodedIndex = -1;
            _nextIndex = 0;
            _ended = false;
            return true;
        }
        catch (SharpGenException)
        {
            _ended = true;
            return false;
        }
    }

    private static void EnsureStarted()
    {
        if (_started)
        {
            return;
        }

        lock (StartupGate)
        {
            if (_started)
            {
                return;
            }

            MediaFactory.MFStartup(useLightVersion: false);
            _started = true;
        }
    }
}
