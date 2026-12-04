using System.IO;
using System.Runtime.InteropServices;
using DesktopBlackHole.Core.Lens;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace DesktopBlackHole.App;

/// <summary>
/// Windows 上的 D3D11 + 着色器呈现。创建设备或编译 HLSL 失败时返回 false，由 CPU 透镜接手。
/// 本层不弹出窗口，在 Linux 上也能编译。
/// </summary>
internal sealed class D3DLensRenderer : IDisposable
{
    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private ID3D11VertexShader? _vertexShader;
    private ID3D11PixelShader? _pixelShader;
    private ID3D11SamplerState? _sampler;
    private ID3D11BlendState? _blend;
    private ID3D11Buffer? _constants;
    private ID3D11Texture2D? _scene;
    private ID3D11ShaderResourceView? _sceneView;
    private ID3D11Texture2D? _accretion;
    private ID3D11ShaderResourceView? _accretionView;
    private ID3D11Texture2D? _target;
    private ID3D11RenderTargetView? _targetView;
    private ID3D11Texture2D? _staging;
    private IDXGIOutputDuplication? _duplication;
    private ID3D11Texture2D? _desktopCopy;
    private int _desktopLeft;
    private int _desktopTop;
    private int _desktopWidth;
    private int _desktopHeight;
    private bool _hasDesktopFrame;
    private bool _duplicationDisabled;
    private int _width;
    private int _height;
    private int _accretionWidth;
    private int _accretionHeight;
    private bool _failed;

    public bool IsAvailable => _device is not null && _context is not null && !_failed;

    public bool CanCaptureDesktopGpu => IsAvailable && !_duplicationDisabled;

    public static D3DLensRenderer? TryCreate(string shaderPath)
    {
        var renderer = new D3DLensRenderer();
        if (!renderer.Initialize(shaderPath))
        {
            renderer.Dispose();
            return null;
        }

        return renderer;
    }

    /// <summary>
    /// 通过 DXGI Desktop Duplication 在 GPU 上直接截取指定屏幕区域写入内部 scene 纹理。
    /// 配合 WDA_EXCLUDEFROMCAPTURE 无需藏窗、无 DwmFlush 阻塞、零闪烁。
    /// </summary>
    public bool TryCaptureDesktopGpu(int screenX, int screenY, int width, int height)
    {
        if (!CanCaptureDesktopGpu || _device is null || _context is null || width <= 0 || height <= 0)
        {
            return false;
        }

        try
        {
            EnsureSize(width, height);
            if (!EnsureDuplicationForPoint(screenX + width / 2, screenY + height / 2) || _duplication is null)
            {
                return false;
            }

            var timeout = _hasDesktopFrame ? 0u : 100u;
            var hr = _duplication.AcquireNextFrame(timeout, out _, out var resource);
            if (hr.Success && resource is not null)
            {
                try
                {
                    using var desktopTexture = resource.QueryInterface<ID3D11Texture2D>();
                    EnsureDesktopCopy(desktopTexture.Description);
                    if (_desktopCopy is not null)
                    {
                        _context.CopyResource(_desktopCopy, desktopTexture);
                        _hasDesktopFrame = true;
                    }
                }
                finally
                {
                    resource.Dispose();
                    try
                    {
                        _duplication.ReleaseFrame();
                    }
                    catch (SharpGen.Runtime.SharpGenException)
                    {
                    }
                }
            }
            else if (hr == Vortice.DXGI.ResultCode.AccessLost)
            {
                DisposeDuplication(keepDesktopCopy: true);
            }
            else if (hr != Vortice.DXGI.ResultCode.WaitTimeout)
            {
                DisposeDuplication(keepDesktopCopy: false);
                _duplicationDisabled = true;
                return false;
            }

            if (!_hasDesktopFrame || _desktopCopy is null)
            {
                return false;
            }

            EnsureSceneTexture(width, height);
            if (_scene is null || _sceneView is null)
            {
                return false;
            }

            var relLeft = screenX - _desktopLeft;
            var relTop = screenY - _desktopTop;
            var srcLeft = Math.Max(0, relLeft);
            var srcTop = Math.Max(0, relTop);
            var srcRight = Math.Min(_desktopWidth, relLeft + width);
            var srcBottom = Math.Min(_desktopHeight, relTop + height);
            if (srcRight <= srcLeft || srcBottom <= srcTop)
            {
                return false;
            }

            var dstX = (uint)(srcLeft - relLeft);
            var dstY = (uint)(srcTop - relTop);
            _context.CopySubresourceRegion(
                _scene,
                0,
                dstX,
                dstY,
                0,
                _desktopCopy,
                0,
                new Box(srcLeft, srcTop, 0, srcRight, srcBottom, 1));
            return true;
        }
        catch (DllNotFoundException)
        {
            DisposeDuplication(keepDesktopCopy: false);
            _duplicationDisabled = true;
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            DisposeDuplication(keepDesktopCopy: false);
            _duplicationDisabled = true;
            return false;
        }
        catch (SharpGen.Runtime.SharpGenException)
        {
            DisposeDuplication(keepDesktopCopy: false);
            _duplicationDisabled = true;
            return false;
        }
    }

    public bool TryRender(
        byte[] destination,
        int width,
        int height,
        int destStride,
        byte[]? scene,
        int sceneStride,
        byte[]? accretion,
        int accretionWidth,
        int accretionHeight,
        int accretionStride,
        in LensConstants constants,
        bool uploadAccretion = true,
        bool sceneAlreadyOnGpu = false)
    {
        if (!IsAvailable || _device is null || _context is null || width <= 0 || height <= 0)
        {
            return false;
        }

        try
        {
            EnsureSize(width, height);
            if (_target is null || _targetView is null || _staging is null || _constants is null)
            {
                return false;
            }

            if (!sceneAlreadyOnGpu)
            {
                UploadTexture(ref _scene, ref _sceneView, BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, scene, width, height, sceneStride);
            }
            else if (_scene is null || _sceneView is null)
            {
                EnsureSceneTexture(width, height);
            }
            if (accretion is not null && accretionWidth > 0 && accretionHeight > 0)
            {
                var sizeChanged = _accretionWidth != accretionWidth || _accretionHeight != accretionHeight;
                if (sizeChanged)
                {
                    DisposeTexture(ref _accretion, ref _accretionView);
                    _accretionWidth = 0;
                    _accretionHeight = 0;
                }

                if (uploadAccretion || sizeChanged || _accretion is null)
                {
                    UploadTexture(ref _accretion, ref _accretionView, BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, accretion, accretionWidth, accretionHeight, accretionStride);
                    _accretionWidth = accretionWidth;
                    _accretionHeight = accretionHeight;
                }
            }

            var copy = constants;
            _context.UpdateSubresource(in copy, _constants, 0, 0, 0);
            _context.OMSetRenderTargets(_targetView);
            _context.OMSetBlendState(_blend);
            _context.RSSetViewport(new Viewport(0, 0, width, height));
            _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            _context.VSSetShader(_vertexShader);
            _context.PSSetShader(_pixelShader);
            _context.PSSetConstantBuffer(0, _constants);
            if (_sceneView is null || _accretionView is null || _sampler is null)
            {
                return false;
            }

            _context.PSSetSampler(0, _sampler);
            _context.PSSetSampler(1, _sampler);
            _context.PSSetShaderResource(0, _sceneView);
            _context.PSSetShaderResource(1, _accretionView);
            _context.ClearRenderTargetView(_targetView, new Color4(0, 0, 0, 0));
            _context.Draw(3, 0);
            _context.CopyResource(_staging, _target);
            _context.Map(_staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None, out var mapped);
            try
            {
                var rowBytes = width * 4;
                for (var y = 0; y < height; y++)
                {
                    Marshal.Copy(IntPtr.Add(mapped.DataPointer, y * (int)mapped.RowPitch), destination, y * destStride, rowBytes);
                }
            }
            finally
            {
                _context.Unmap(_staging, 0);
            }

            return true;
        }
        catch (DllNotFoundException)
        {
            _failed = true;
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            _failed = true;
            return false;
        }
        catch (SharpGen.Runtime.SharpGenException)
        {
            _failed = true;
            return false;
        }
    }

    public void Dispose()
    {
        DisposeDuplication(keepDesktopCopy: false);
        DisposeTexture(ref _scene, ref _sceneView);
        DisposeTexture(ref _accretion, ref _accretionView);
        _targetView?.Dispose();
        _target?.Dispose();
        _staging?.Dispose();
        _constants?.Dispose();
        _blend?.Dispose();
        _sampler?.Dispose();
        _pixelShader?.Dispose();
        _vertexShader?.Dispose();
        _context?.Dispose();
        _device?.Dispose();
        _targetView = null;
        _target = null;
        _staging = null;
        _constants = null;
        _blend = null;
        _sampler = null;
        _pixelShader = null;
        _vertexShader = null;
        _context = null;
        _device = null;
        _width = 0;
        _height = 0;
    }

    private bool Initialize(string shaderPath)
    {
        try
        {
            if (!TryCreateDevice(out _device, out _context) || _device is null || _context is null)
            {
                return false;
            }

            if (!File.Exists(shaderPath))
            {
                return false;
            }

            // 必须以 UTF-8 字节数组编译：Vortice 的 string 重载会把中文注释按字符数截断末尾，导致 HLSL 编译失败。
            var sourceBytes = File.ReadAllBytes(shaderPath);
            if (!TryCompile(sourceBytes, shaderPath, "vs_main", "vs_4_0", out var vsBlob, out var vsError) || vsBlob is null)
            {
                vsError?.Dispose();
                return false;
            }

            vsError?.Dispose();
            if (!TryCompile(sourceBytes, shaderPath, "main", "ps_4_0", out var psBlob, out var psError) || psBlob is null)
            {
                vsBlob.Dispose();
                psError?.Dispose();
                return false;
            }

            psError?.Dispose();
            _vertexShader = _device.CreateVertexShader(vsBlob);
            _pixelShader = _device.CreatePixelShader(psBlob);
            vsBlob.Dispose();
            psBlob.Dispose();

            _sampler = _device.CreateSamplerState(new SamplerDescription
            {
                Filter = Filter.MinMagMipLinear,
                AddressU = TextureAddressMode.Clamp,
                AddressV = TextureAddressMode.Clamp,
                AddressW = TextureAddressMode.Clamp,
                MaxLOD = float.MaxValue,
            });
            // HLSL 已经输出预乘后的 Pbgra32，这里关闭混合直接写出，避免再乘一次 alpha 导致边缘发暗。
            _blend = _device.CreateBlendState(BlendDescription.Opaque);
            _constants = _device.CreateBuffer(
                (uint)Marshal.SizeOf<LensConstants>(),
                BindFlags.ConstantBuffer,
                ResourceUsage.Default,
                CpuAccessFlags.None,
                ResourceOptionFlags.None,
                0);
            var blank = new byte[4];
            UploadTexture(ref _scene, ref _sceneView, BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, blank, 1, 1, 4);
            UploadTexture(ref _accretion, ref _accretionView, BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, blank, 1, 1, 4);
            _accretionWidth = 1;
            _accretionHeight = 1;
            return _vertexShader is not null && _pixelShader is not null && _sampler is not null && _blend is not null && _constants is not null && _sceneView is not null && _accretionView is not null;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        catch (SharpGen.Runtime.SharpGenException)
        {
            return false;
        }
    }

    private static bool TryCreateDevice(out ID3D11Device? device, out ID3D11DeviceContext? context)
    {
        device = null;
        context = null;
        FeatureLevel[] levels = [FeatureLevel.Level_11_0, FeatureLevel.Level_10_0];

        // 优先在拥有物理显示输出的显卡适配器上建设备（兼容双显卡笔记本），确保 DXGI Desktop Duplication 可用。
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            for (uint adapterIndex = 0; factory.EnumAdapters1(adapterIndex, out var adapter).Success; adapterIndex++)
            {
                using (adapter)
                {
                    if ((adapter.Description1.Flags & AdapterFlags.Software) != 0)
                    {
                        continue;
                    }

                    if (!adapter.EnumOutputs(0, out var firstOutput).Success || firstOutput is null)
                    {
                        continue;
                    }

                    firstOutput.Dispose();
                    var result = D3D11.D3D11CreateDevice(
                        adapter.NativePointer,
                        DriverType.Unknown,
                        DeviceCreationFlags.BgraSupport,
                        levels,
                        out var created,
                        out var immediate);
                    if (result.Success && created is not null && immediate is not null)
                    {
                        device = created;
                        context = immediate;
                        return true;
                    }

                    created?.Dispose();
                    immediate?.Dispose();
                }
            }
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
        catch (SharpGen.Runtime.SharpGenException)
        {
        }

        foreach (var driver in new[] { DriverType.Hardware, DriverType.Warp, DriverType.Reference })
        {
            var result = D3D11.D3D11CreateDevice(
                IntPtr.Zero,
                driver,
                DeviceCreationFlags.BgraSupport,
                levels,
                out var created,
                out var immediate);
            if (result.Success && created is not null && immediate is not null)
            {
                device = created;
                context = immediate;
                return true;
            }

            created?.Dispose();
            immediate?.Dispose();
        }

        return false;
    }

    private bool EnsureDuplicationForPoint(int centerX, int centerY)
    {
        if (_device is null || _duplicationDisabled)
        {
            return false;
        }

        if (_duplication is not null
            && centerX >= _desktopLeft
            && centerX < _desktopLeft + _desktopWidth
            && centerY >= _desktopTop
            && centerY < _desktopTop + _desktopHeight)
        {
            return true;
        }

        using var dxgiDevice = _device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgiDevice.GetAdapter();

        IDXGIOutput? matched = null;
        IDXGIOutput? fallback = null;
        for (uint outputIndex = 0; adapter.EnumOutputs(outputIndex, out var output).Success; outputIndex++)
        {
            if (output is null)
            {
                continue;
            }

            var bounds = output.Description.DesktopCoordinates;
            if (centerX >= bounds.Left && centerX < bounds.Right && centerY >= bounds.Top && centerY < bounds.Bottom)
            {
                matched = output;
                break;
            }

            if (fallback is null)
            {
                fallback = output;
            }
            else
            {
                output.Dispose();
            }
        }

        var chosen = matched ?? fallback;
        if (matched is not null)
        {
            fallback?.Dispose();
        }

        if (chosen is null)
        {
            _duplicationDisabled = true;
            return false;
        }

        using (chosen)
        {
            var bounds = chosen.Description.DesktopCoordinates;
            var width = bounds.Right - bounds.Left;
            var height = bounds.Bottom - bounds.Top;
            if (width <= 0 || height <= 0)
            {
                _duplicationDisabled = true;
                return false;
            }

            if (_duplication is not null
                && _desktopLeft == bounds.Left
                && _desktopTop == bounds.Top
                && _desktopWidth == width
                && _desktopHeight == height)
            {
                return true;
            }

            DisposeDuplication(keepDesktopCopy: false);
            using var output1 = chosen.QueryInterface<IDXGIOutput1>();
            _duplication = output1.DuplicateOutput(_device);
            _desktopLeft = bounds.Left;
            _desktopTop = bounds.Top;
            _desktopWidth = width;
            _desktopHeight = height;
            return _duplication is not null;
        }
    }

    private void EnsureDesktopCopy(Texture2DDescription sourceDesc)
    {
        if (_device is null)
        {
            return;
        }

        if (_desktopCopy is not null)
        {
            var existing = _desktopCopy.Description;
            if (existing.Width == sourceDesc.Width
                && existing.Height == sourceDesc.Height
                && existing.Format == sourceDesc.Format)
            {
                return;
            }

            _desktopCopy.Dispose();
            _desktopCopy = null;
        }

        var desc = new Texture2DDescription
        {
            Width = sourceDesc.Width,
            Height = sourceDesc.Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = sourceDesc.Format,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource,
            CPUAccessFlags = CpuAccessFlags.None,
        };
        _desktopCopy = _device.CreateTexture2D(desc);
    }

    private void EnsureSceneTexture(int width, int height)
    {
        if (_device is null || width <= 0 || height <= 0)
        {
            return;
        }

        if (_scene is not null && _sceneView is not null)
        {
            var desc = _scene.Description;
            if (desc.Width == (uint)width && desc.Height == (uint)height)
            {
                return;
            }

            DisposeTexture(ref _scene, ref _sceneView);
        }

        var sceneDesc = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource,
            CPUAccessFlags = CpuAccessFlags.None,
        };
        _scene = _device.CreateTexture2D(sceneDesc);
        _sceneView = _device.CreateShaderResourceView(_scene);
    }

    private void DisposeDuplication(bool keepDesktopCopy)
    {
        _duplication?.Dispose();
        _duplication = null;
        if (!keepDesktopCopy)
        {
            _desktopCopy?.Dispose();
            _desktopCopy = null;
            _hasDesktopFrame = false;
            _desktopLeft = 0;
            _desktopTop = 0;
            _desktopWidth = 0;
            _desktopHeight = 0;
        }
    }

    private static bool TryCompile(byte[] sourceBytes, string path, string entry, string profile, out Blob? blob, out Blob? error)
    {
        var result = Compiler.Compile(
            sourceBytes,
            null!,
            null!,
            entry,
            path,
            profile,
            ShaderFlags.OptimizationLevel3,
            EffectFlags.None,
            out blob,
            out error);
        return result.Success && blob is not null;
    }

    private void EnsureSize(int width, int height)
    {
        if (_device is null || (_width == width && _height == height && _target is not null))
        {
            return;
        }

        _targetView?.Dispose();
        _target?.Dispose();
        _staging?.Dispose();
        DisposeTexture(ref _scene, ref _sceneView);
        _targetView = null;
        _target = null;
        _staging = null;
        _width = width;
        _height = height;

        var color = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget,
            CPUAccessFlags = CpuAccessFlags.None,
        };
        _target = _device.CreateTexture2D(color);
        _targetView = _device.CreateRenderTargetView(_target);
        color.BindFlags = BindFlags.None;
        color.Usage = ResourceUsage.Staging;
        color.CPUAccessFlags = CpuAccessFlags.Read;
        _staging = _device.CreateTexture2D(color);
    }

    private void UploadTexture(
        ref ID3D11Texture2D? texture,
        ref ID3D11ShaderResourceView? view,
        BindFlags bind,
        ResourceUsage usage,
        CpuAccessFlags cpu,
        byte[]? data,
        int width,
        int height,
        int stride)
    {
        if (_device is null || _context is null || width <= 0 || height <= 0)
        {
            return;
        }

        if (texture is null)
        {
            var desc = new Texture2DDescription
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = usage,
                BindFlags = bind,
                CPUAccessFlags = cpu,
            };
            texture = _device.CreateTexture2D(desc);
            view = _device.CreateShaderResourceView(texture);
        }

        if (data is not null && data.Length >= stride * height)
        {
            _context.UpdateSubresource(data, texture, 0, (uint)stride, (uint)(stride * height));
        }
    }

    private static void DisposeTexture(ref ID3D11Texture2D? texture, ref ID3D11ShaderResourceView? view)
    {
        view?.Dispose();
        texture?.Dispose();
        view = null;
        texture = null;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct LensConstants
{
    public float HoleCenterU;
    public float HoleCenterV;
    public float EventHorizon;
    public float WarpRadius;
    public float Strength;
    public float Aspect;
    public float HasAccretion;
    public float HasScene;
    public float Time;
    public float IsBlackBackdrop;
    public float Pad1;
    public float Pad2;

    public static LensConstants From(
        LensParameters parameters,
        int width,
        int height,
        bool hasAccretion,
        bool hasScene,
        float time,
        bool isBlackBackdrop = false)
    {
        LensUvWarp.ToShaderParameters(
            parameters,
            width,
            height,
            out var cu,
            out var cv,
            out var horizon,
            out var warp,
            out var strength,
            out var aspect);
        return new LensConstants
        {
            HoleCenterU = cu,
            HoleCenterV = cv,
            EventHorizon = horizon,
            WarpRadius = warp,
            Strength = strength,
            Aspect = aspect,
            HasAccretion = hasAccretion ? 1f : 0f,
            HasScene = hasScene ? 1f : 0f,
            Time = time,
            IsBlackBackdrop = isBlackBackdrop ? 1f : 0f,
        };
    }
}
