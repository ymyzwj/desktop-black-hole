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
    private int _width;
    private int _height;
    private int _accretionWidth;
    private int _accretionHeight;
    private bool _failed;

    public bool IsAvailable => _device is not null && _context is not null && !_failed;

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
        in LensConstants constants)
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

            UploadTexture(ref _scene, ref _sceneView, BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, scene, width, height, sceneStride);
            if (accretion is not null && accretionWidth > 0 && accretionHeight > 0)
            {
                if (_accretionWidth != accretionWidth || _accretionHeight != accretionHeight)
                {
                    DisposeTexture(ref _accretion, ref _accretionView);
                    _accretionWidth = 0;
                    _accretionHeight = 0;
                }

                UploadTexture(ref _accretion, ref _accretionView, BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, accretion, accretionWidth, accretionHeight, accretionStride);
                _accretionWidth = accretionWidth;
                _accretionHeight = accretionHeight;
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

            var source = File.ReadAllText(shaderPath);
            if (!TryCompile(source, shaderPath, "vs_main", "vs_4_0", out var vsBlob, out var vsError) || vsBlob is null)
            {
                vsError?.Dispose();
                return false;
            }

            vsError?.Dispose();
            if (!TryCompile(source, shaderPath, "main", "ps_4_0", out var psBlob, out var psError) || psBlob is null)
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
            // 着色器已经预乘 alpha。再开 AlphaBlend 会把 rgb 乘两次 a，半透明边缘发黑。
            // 原样写入，和 CPU 路径的预乘结果一致。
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

    private static bool TryCompile(string source, string path, string entry, string profile, out Blob? blob, out Blob? error)
    {
        var result = Compiler.Compile(source, entry, path, profile, out blob, out error);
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
    public float Pad0;
    public float Pad1;
    public float Pad2;

    public static LensConstants From(
        LensParameters parameters,
        int width,
        int height,
        bool hasAccretion,
        bool hasScene,
        float time)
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
        };
    }
}
