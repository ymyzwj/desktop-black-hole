using DesktopBlackHole.Core.Assets;

namespace DesktopBlackHole.App;

/// <summary>
/// 把 <c>disk-loop.mp4</c> 播成吸积盘。每次只解当前帧，缩到 720 并抵消推近，片尾溶回开头。
/// 解不开时调用方继续用静帧。输出仍是绿幕，由透镜里现有的抠像处理。
/// </summary>
internal sealed class AccretionDiskLoopPlayer : IDisposable
{
    public const int OutputSize = 720;

    private readonly H264DiskReader _reader;
    private readonly byte[] _current;
    private readonly byte[] _start;
    private readonly byte[] _blended;
    private byte[] _shown;
    private int _readyIndex = -1;
    private float _lastBlend = -1f;
    private bool _hasFrame;
    private bool _hasStart;
    private bool _broken;

    private AccretionDiskLoopPlayer(H264DiskReader reader)
    {
        _reader = reader;
        var bytes = OutputSize * OutputSize * 4;
        _current = new byte[bytes];
        _start = new byte[bytes];
        _blended = new byte[bytes];
        _shown = _current;
    }

    public byte[] Pixels => _shown;

    public int Width => OutputSize;

    public int Height => OutputSize;

    public int Stride => OutputSize * 4;

    public static AccretionDiskLoopPlayer? TryOpen(string? path)
    {
        var reader = H264DiskReader.TryOpen(path);
        if (reader is null)
        {
            return null;
        }

        var player = new AccretionDiskLoopPlayer(reader);
        try
        {
            if (!player.WarmStart())
            {
                player.Dispose();
                return null;
            }

            return player;
        }
        catch (Exception)
        {
            player.Dispose();
            return null;
        }
    }

    public bool TryPresent(TimeSpan elapsed, out bool changed)
    {
        changed = false;
        if (_broken)
        {
            return _hasFrame;
        }

        try
        {
            return Present(elapsed, out changed);
        }
        catch (Exception)
        {
            _broken = true;
            return _hasFrame;
        }
    }

    public void Dispose()
    {
        _reader.Dispose();
    }

    private bool WarmStart()
    {
        if (!_reader.TryAdvanceTo(0))
        {
            return false;
        }

        NormalizeInto(_current, 0);
        Buffer.BlockCopy(_current, 0, _start, 0, _current.Length);
        _readyIndex = 0;
        _hasStart = true;
        _hasFrame = true;
        _shown = _current;
        return true;
    }

    private bool Present(TimeSpan elapsed, out bool changed)
    {
        changed = false;
        var pose = DiskLoopPlayback.At(elapsed, _reader.FrameCount, _reader.FramesPerSecond);
        var frameUpdated = false;
        if (pose.FrameIndex != _readyIndex)
        {
            if (_reader.TryAdvanceTo(pose.FrameIndex))
            {
                NormalizeInto(_current, pose.FrameIndex);
                _readyIndex = pose.FrameIndex;
                _hasFrame = true;
                frameUpdated = true;
                if (pose.FrameIndex == 0)
                {
                    Buffer.BlockCopy(_current, 0, _start, 0, _current.Length);
                    _hasStart = true;
                }
            }
            else if (!_hasFrame)
            {
                return false;
            }
        }

        var blend = pose.BlendToStart > 0.0001f && _hasStart ? pose.BlendToStart : 0f;
        var blendChanged = MathF.Abs(blend - _lastBlend) > 0.0005f;
        if (frameUpdated || blendChanged)
        {
            if (blend > 0f)
            {
                AccretionDiskCompositor.Lerp(_current, _start, blend, _blended);
                _shown = _blended;
            }
            else
            {
                _shown = _current;
            }

            _lastBlend = blend;
            changed = true;
        }

        return _hasFrame;
    }

    private void NormalizeInto(byte[] destination, int frameIndex)
    {
        var framing = DiskLoopFraming.At(frameIndex, _reader.FrameCount);
        AccretionDiskCompositor.Normalize(
            _reader.Pixels,
            _reader.Width,
            _reader.Height,
            _reader.PackedStride,
            framing.Scale,
            framing.CenterX,
            framing.CenterY,
            destination,
            OutputSize,
            OutputSize,
            Stride);
    }
}
