// Derived from the native NVC 3.2 Media Foundation and WASAPI prototype.
// The caller owns the workers. All callbacks run synchronously on their entering
// thread, with no managed references retained by the native code.
#define NOMINMAX
#include <algorithm>
#include <audioclient.h>
#include <cmath>
#include <codecapi.h>
#include <memory>
#include <mfapi.h>
#include <mferror.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <mmdeviceapi.h>
#include <tuple>
#include <vector>
#include <wincodec.h>
#include <windows.h>
#include <wmcodecdsp.h>
#include <wrl/client.h>
#include <wrl/implements.h>
using namespace Microsoft::WRL;
using namespace std;
#define API extern "C" __declspec(dllexport) int
static void check(HRESULT result)
{
    if (FAILED(result))
        throw result;
}
#define END                                                                                                            \
    catch (HRESULT h)                                                                                                  \
    {                                                                                                                  \
        return h;                                                                                                      \
    }                                                                                                                  \
    catch (...)                                                                                                        \
    {                                                                                                                  \
        return E_FAIL;                                                                                                 \
    }                                                                                                                  \
    return 0;
struct Runtime
{
    Runtime()
    {
        check(CoInitializeEx(nullptr, COINIT_MULTITHREADED));
        auto hr = MFStartup(MF_VERSION);
        if (FAILED(hr))
        {
            CoUninitialize();
            throw hr;
        }
    }
    ~Runtime()
    {
        MFShutdown();
        CoUninitialize();
    }
};
using Sample = ComPtr<IMFSample>;
using Type = ComPtr<IMFMediaType>;
Sample makeSample(DWORD n, const BYTE *src = nullptr)
{
    Sample s;
    ComPtr<IMFMediaBuffer> b;
    check(MFCreateSample(&s));
    check(MFCreateMemoryBuffer(n, &b));
    if (src)
    {
        BYTE *p;
        check(b->Lock(&p, nullptr, nullptr));
        memcpy(p, src, n);
        b->Unlock();
        check(b->SetCurrentLength(n));
    }
    check(s->AddBuffer(b.Get()));
    return s;
}
vector<BYTE> bytes(IMFSample *s)
{
    ComPtr<IMFMediaBuffer> b;
    check(s->ConvertToContiguousBuffer(&b));
    BYTE *p;
    DWORD n;
    check(b->Lock(&p, nullptr, &n));
    struct Unlock
    {
        IMFMediaBuffer *buffer;
        ~Unlock()
        {
            buffer->Unlock();
        }
    } lock{b.Get()};
    return vector<BYTE>(p, p + n);
}
struct Mode
{
    UINT32 width = 1280, height = 720, num = 30, den = 1;
    UINT32 fps() const
    {
        return max(1u, UINT32(round(double(num) / den)));
    }
    UINT32 rate() const
    {
        return UINT32(clamp(1600000. * width * height * num / den / (1280. * 720 * 30), 350000., 1600000.));
    }
};
thread_local Mode dim;
Type video(GUID g)
{
    Type t;
    check(MFCreateMediaType(&t));
    check(t->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video));
    check(t->SetGUID(MF_MT_SUBTYPE, g));
    check(MFSetAttributeSize(t.Get(), MF_MT_FRAME_SIZE, dim.width, dim.height));
    check(MFSetAttributeRatio(t.Get(), MF_MT_FRAME_RATE, dim.num, dim.den));
    check(MFSetAttributeRatio(t.Get(), MF_MT_PIXEL_ASPECT_RATIO, 1, 1));
    t->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive);
    return t;
}
using Active = int (*)(void *);
using Emit = void (*)(void *, BYTE *, int, int, int);
struct Sink
{
    void *context;
    Emit emit;
    void operator()(BYTE *data, int size, int width, int height) const
    {
        emit(context, data, size, width, height);
    }
};
struct Codec
{
    ComPtr<IMFTransform> m;
    bool enc;
    UINT32 w = 0, h = 0, stride = 0, display = 0;
    long long frame = 0;
    vector<BYTE> config;
    void option(GUID id, ULONG value, bool boolean = false)
    {
        ComPtr<ICodecAPI> a;
        check(m.As(&a));
        VARIANT v{};
        v.vt = VARTYPE(boolean ? VT_BOOL : VT_UI4);
        if (boolean)
            v.boolVal = value ? VARIANT_TRUE : VARIANT_FALSE;
        else
            v.ulVal = value;
        check(a->SetValue(&id, &v));
    }
    void format()
    {
        for (DWORD i = 0;; i++)
        {
            Type t;
            check(m->GetOutputAvailableType(0, i, &t));
            GUID g;
            check(t->GetGUID(MF_MT_SUBTYPE, &g));
            if (g != MFVideoFormat_NV12)
                continue;
            check(MFGetAttributeSize(t.Get(), MF_MT_FRAME_SIZE, &w, &h));
            if (!w || !h || w > 1280 || h > 736)
                throw HRESULT(E_INVALIDARG);
            check(m->SetOutputType(0, t.Get(), 0));
            MFVideoArea area{};
            display = h;
            if (SUCCEEDED(t->GetBlob(MF_MT_MINIMUM_DISPLAY_APERTURE, (BYTE *)&area, sizeof(area), nullptr)) &&
                area.Area.cy > 0 && UINT32(area.Area.cy) <= h)
                display = area.Area.cy;
            stride = MFGetAttributeUINT32(t.Get(), MF_MT_DEFAULT_STRIDE, w);
            break;
        }
    }
    Codec(bool encode) : enc(encode)
    {
        check(CoCreateInstance(enc ? CLSID_CMSH264EncoderMFT : CLSID_CMSH264DecoderMFT, nullptr, CLSCTX_INPROC_SERVER,
                               IID_PPV_ARGS(&m)));
        ComPtr<IMFAttributes> attrs;
        if (SUCCEEDED(m->GetAttributes(&attrs)) && attrs)
        {
            attrs->SetUINT32(MF_LOW_LATENCY, 1);
        }
        auto t = video(MFVideoFormat_H264);
        if (enc)
        {
            option(CODECAPI_AVLowLatencyMode, 1, true);
            option(CODECAPI_AVEncMPVDefaultBPictureCount, 0);
            t->SetUINT32(MF_MT_AVG_BITRATE, dim.rate());
            t->SetUINT32(MF_MT_MPEG2_PROFILE, eAVEncH264VProfile_Base);
            check(m->SetOutputType(0, t.Get(), 0));
            check(m->SetInputType(0, video(MFVideoFormat_NV12).Get(), 0));
            option(CODECAPI_AVEncMPVGOPSize, dim.fps());
            option(CODECAPI_AVLowLatencyMode, 1, true);
        }
        else
        {
            option(CODECAPI_AVLowLatencyMode, 1);
            check(m->SetInputType(0, t.Get(), 0));
            format();
        }
        check(m->ProcessMessage(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, 0));
        check(m->ProcessMessage(MFT_MESSAGE_NOTIFY_START_OF_STREAM, 0));
    }
    void output(vector<BYTE> v, Sink sink)
    {
        if (enc)
        {
            // Prepend cached SPS and PPS to every IDR so peers can join after startup or frame loss.
            bool idr = false;
            vector<pair<size_t, int>> nals;
            for (size_t i = 2; i + 1 < v.size(); i++)
                if (v[i] == 1 && !v[i - 1] && !v[i - 2])
                {
                    int nal = v[i + 1] & 31;
                    nals.emplace_back(i - (i >= 3 && !v[i - 3] ? 3 : 2), nal);
                    idr |= nal == 5;
                }
            if (nals.empty())
                throw HRESULT(E_FAIL);
            vector<BYTE> header;
            int mask = 0;
            for (size_t i = 0; i < nals.size(); i++)
            {
                auto [start, nal] = nals[i];
                int index = nal - 7;
                if (index >= 0 && index < 2)
                {
                    mask |= 1 << index;
                    header.insert(header.end(), v.begin() + start,
                                  v.begin() + (i + 1 < nals.size() ? nals[i + 1].first : v.size()));
                }
            }
            if (mask == 3)
                config = header;
            else if (idr)
            {
                if (config.empty())
                    throw HRESULT(E_FAIL);
                v.insert(v.begin(), config.begin(), config.end());
            }
            sink(v.data(), (int)v.size(), 0, 0);
            return;
        }
        if (stride < w || stride > 4096 || w % 2 || h % 2 || v.size() < stride * h * 3 / 2)
            throw HRESULT(E_FAIL);
        vector<BYTE> rgb(w * h * 4);
        for (unsigned y = 0; y < h; y++)
            for (unsigned x = 0; x < w; x++)
            {
                int l = 298 * (v[y * stride + x] - 16) + 128;
                auto uv = v.data() + (h + y / 2) * stride + (x & ~1u);
                int u = uv[0] - 128, r = uv[1] - 128;
                auto p = &rgb[(y * w + x) * 4];
                p[0] = BYTE(clamp((l + 516 * u) >> 8, 0, 255));
                p[1] = BYTE(clamp((l - 100 * u - 208 * r) >> 8, 0, 255));
                p[2] = BYTE(clamp((l + 409 * r) >> 8, 0, 255));
                p[3] = 255;
            }
        sink(rgb.data(), w * display * 4, w, display);
    }
    void feed(Sample s, Sink sink)
    {
        if (enc && frame % dim.fps() == 0)
            option(CODECAPI_AVEncVideoForceKeyFrame, 1);
        s->SetSampleTime(frame++ * 10000000LL * dim.den / dim.num);
        s->SetSampleDuration(10000000LL * dim.den / dim.num);
        check(m->ProcessInput(0, s.Get(), 0));
        for (;;)
        {
            MFT_OUTPUT_STREAM_INFO info{};
            auto hr = m->GetOutputStreamInfo(0, &info);
            if (hr == MF_E_TRANSFORM_TYPE_NOT_SET)
                return;
            check(hr);
            Sample out;
            MFT_OUTPUT_DATA_BUFFER b{};
            DWORD status = 0;
            if (!(info.dwFlags & MFT_OUTPUT_STREAM_PROVIDES_SAMPLES))
            {
                out = makeSample(info.cbSize);
                b.pSample = out.Get();
            }
            hr = m->ProcessOutput(0, 1, &b, &status);
            if (b.pEvents)
                b.pEvents->Release();
            if (!out && b.pSample)
                out.Attach(b.pSample);
            if (hr == MF_E_TRANSFORM_NEED_MORE_INPUT)
                return;
            if (hr == MF_E_TRANSFORM_STREAM_CHANGE)
            {
                format();
                continue;
            }
            check(hr);
            if (out)
                output(bytes(out.Get()), sink);
        }
    }
};
API Decode(void *context, int (*read)(void *, BYTE *, int), Emit output)
{
    try
    {
        Runtime rt;
        dim = {};
        Codec decoder(false);
        vector<BYTE> b(17992 * 32);
        for (;;)
        {
            int n = read(context, b.data(), (int)b.size());
            if (n <= 0)
                break;
            if (size_t(n) > b.size())
                throw HRESULT(E_INVALIDARG);
            decoder.feed(makeSample(n, b.data()), {context, output});
        }
    }
    END
}

#ifdef MESSENGER_MEDIA_TEST
API Pattern(void *context, Emit output)
{
    constexpr int width = 1280, height = 720, count = 60;
    Sink sink{context, output};
    try
    {
        Runtime rt;
        dim = {};
        Codec e(true);
        vector<BYTE> b(width * height * 3 / 2, 128);
        const int bars[][3] = {{225, 128, 128}, {210, 16, 146}, {170, 166, 16}, {145, 54, 34},
                               {106, 202, 222}, {81, 90, 240},  {65, 240, 110}, {200, 100, 150}};
        for (int i = 0; i < count; i++)
        {
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x += 2)
                {
                    auto c = bars[x * 8 / width];
                    bool marker = abs(x - (i * width / 60)) < width / 25;
                    b[y * width + x] = b[y * width + x + 1] = BYTE(marker ? 235 : (y > height * 3 / 4 ? c[0] / 2 : c[0]));
                    if (!(y & 1))
                    {
                        auto uv = b.data() + width * height + y / 2 * width + x;
                        uv[0] = BYTE(marker ? 128 : c[1]);
                        uv[1] = BYTE(marker ? 128 : c[2]);
                    }
                }
            e.feed(makeSample((DWORD)b.size(), b.data()), sink);
        }
    }
    END
}
#endif
struct Choice
{
    Mode m;
    Type type;
    GUID sub;
};
vector<BYTE> unpack(IMFSample *s, GUID sub, IWICImagingFactory *wic)
{
    int w = dim.width, h = dim.height;
    auto src = bytes(s);
    vector<BYTE> out(w * h * 3 / 2);
    if (sub == MFVideoFormat_MJPG)
    {
        ComPtr<IWICStream> stream;
        check(wic->CreateStream(&stream));
        check(stream->InitializeFromMemory(src.data(), (DWORD)src.size()));
        ComPtr<IWICBitmapDecoder> decoder;
        check(wic->CreateDecoderFromStream(stream.Get(), nullptr, WICDecodeMetadataCacheOnDemand, &decoder));
        ComPtr<IWICBitmapFrameDecode> frame;
        check(decoder->GetFrame(0, &frame));
        UINT jpegWidth, jpegHeight;
        check(frame->GetSize(&jpegWidth, &jpegHeight));
        if (jpegWidth != UINT(w) || jpegHeight != UINT(h))
            throw HRESULT(MF_E_INVALIDMEDIATYPE);
        ComPtr<IWICBitmapSource> rgb;
        check(WICConvertBitmapSource(GUID_WICPixelFormat24bppBGR, frame.Get(), &rgb));
        vector<BYTE> pixels(w * h * 3);
        check(rgb->CopyPixels(nullptr, w * 3, (UINT)pixels.size(), pixels.data()));
        for (int y = 0; y < h; y += 2)
            for (int x = 0; x < w; x += 2)
            {
                int u = 0, v = 0;
                for (int k = 0; k < 4; k++)
                {
                    int pos = (y + k / 2) * w + x + k % 2;
                    auto p = &pixels[pos * 3];
                    int b = p[0], g = p[1], r = p[2];
                    out[pos] = BYTE(16 + ((66 * r + 129 * g + 25 * b + 128) >> 8));
                    u += -38 * r - 74 * g + 112 * b;
                    v += 112 * r - 94 * g - 18 * b;
                }
                int pos = w * h + y / 2 * w + x;
                out[pos] = BYTE(128 + ((u + 512) >> 10));
                out[pos + 1] = BYTE(128 + ((v + 512) >> 10));
            }
    }
    else if (sub == MFVideoFormat_YUY2)
    {
        if (src.size() < size_t(w) * h * 2)
            throw HRESULT(MF_E_BUFFERTOOSMALL);
        for (int i = 0; i < w * h; i += 2)
        {
            out[i] = src[i * 2];
            out[i + 1] = src[i * 2 + 2];
            if ((i / w) % 2 == 0)
            {
                int j = w * h + i / w / 2 * w + i % w;
                out[j] = src[i * 2 + 1];
                out[j + 1] = src[i * 2 + 3];
            }
        }
    }
    else
    {
        if (src.size() < out.size())
            throw HRESULT(MF_E_BUFFERTOOSMALL);
        memcpy(out.data(), src.data(), out.size());
    }
    return out;
}
// Only one request is outstanding. A synchronous ReadSample can block forever
// on a disconnected camera. Poll the event so call cancellation wins promptly.
struct CameraReader final : RuntimeClass<RuntimeClassFlags<ClassicCom>, IMFSourceReaderCallback>
{
    HANDLE ready = CreateEvent(nullptr, FALSE, FALSE, nullptr);
    Sample sample;
    DWORD flags{};
    HRESULT result{};
    ~CameraReader()
    {
        if (ready)
            CloseHandle(ready);
    }
    HRESULT STDMETHODCALLTYPE OnReadSample(HRESULT status, DWORD, DWORD sampleFlags, LONGLONG,
                                           IMFSample *frame) override
    {
        result = status;
        flags = sampleFlags;
        sample = frame;
        SetEvent(ready);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnEvent(DWORD, IMFMediaEvent *) override
    {
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnFlush(DWORD) override
    {
        return S_OK;
    }
};

API Camera(void *context, Active running, Emit output, int attempt)
{
    try
    {
        Runtime rt;
        if (!running(context))
            return 0;
        ComPtr<IMFMediaSource> source;
        ComPtr<IMFAttributes> a;
        check(MFCreateAttributes(&a, 4));
        check(a->SetGUID(MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID));
        IMFActivate **list = nullptr;
        UINT32 count = 0;
        check(MFEnumDeviceSources(a.Get(), &list, &count));
        if (!running(context))
        {
            for (unsigned i = 0; i < count; i++)
                list[i]->Release();
            CoTaskMemFree(list);
            return 0;
        }
        HRESULT hr = count ? list[0]->ActivateObject(IID_PPV_ARGS(&source)) : MF_E_NOT_FOUND;
        for (unsigned i = 0; i < count; i++)
            list[i]->Release();
        CoTaskMemFree(list);
        check(hr);
        struct Guard
        {
            IMFMediaSource *s;
            ~Guard()
            {
                s->Shutdown();
            }
        } guard{source.Get()};
        a->DeleteAllItems();
        check(a->SetUINT32(MF_READWRITE_DISABLE_CONVERTERS, TRUE));
        auto reader = Make<CameraReader>();
        if (!reader || !reader->ready)
            throw HRESULT(E_OUTOFMEMORY);
        check(a->SetUnknown(MF_SOURCE_READER_ASYNC_CALLBACK, reader.Get()));
        ComPtr<IMFSourceReader> r;
        check(MFCreateSourceReaderFromMediaSource(source.Get(), a.Get(), &r));
        constexpr DWORD id = DWORD(MF_SOURCE_READER_FIRST_VIDEO_STREAM);
        vector<Choice> choices;
        for (DWORD i = 0;; i++)
        {
            Choice c{};
            if (FAILED(r->GetNativeMediaType(id, i, &c.type)))
                break;
            if (FAILED(c.type->GetGUID(MF_MT_SUBTYPE, &c.sub)) ||
                (c.sub != MFVideoFormat_MJPG && c.sub != MFVideoFormat_NV12 && c.sub != MFVideoFormat_YUY2))
                continue;
            auto &d = c.m;
            if (FAILED(MFGetAttributeSize(c.type.Get(), MF_MT_FRAME_SIZE, &d.width, &d.height)) ||
                FAILED(MFGetAttributeRatio(c.type.Get(), MF_MT_FRAME_RATE, &d.num, &d.den)) || !d.num || !d.den ||
                d.width % 2 || d.height % 2)
                continue;
            if (!d.width || !d.height || d.width > 1280 || d.height > 720 || double(d.num) / d.den > 30.1)
                continue;
            choices.push_back(c);
        }
        auto rank = [](const Choice &c) {
            auto m = c.m;
            double fps = double(m.num) / m.den, pixels = double(m.width) * m.height;
            return make_tuple(fps >= 23, pixels, fps, c.sub == MFVideoFormat_NV12, c.sub != MFVideoFormat_MJPG);
        };
        sort(choices.begin(), choices.end(), [&](auto &x, auto &y) { return rank(x) > rank(y); });
        GUID sub{};
        for (auto &c : choices)
        {
            if (attempt == 2 && c.sub != MFVideoFormat_YUY2)
                continue;
            if (attempt == 3 && c.sub == MFVideoFormat_MJPG)
                continue;
            if (attempt >= 3 && (c.m.width > 640 || c.m.height > 480))
                continue;
            if (SUCCEEDED(r->SetCurrentMediaType(id, nullptr, c.type.Get())))
            {
                dim = c.m;
                sub = c.sub;
                break;
            }
        }
        if (sub == GUID_NULL)
            throw HRESULT(MF_E_INVALIDMEDIATYPE);
        ComPtr<IWICImagingFactory> wic;
        check(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&wic)));
        Codec encoder(true);
        unsigned failures = 0;
        while (running(context))
        {
            check(r->ReadSample(id, 0, nullptr, nullptr, nullptr, nullptr));
            for (unsigned wait = 0;; wait++)
            {
                DWORD status = WaitForSingleObject(reader->ready, 50);
                if (!running(context))
                    return 0;
                if (status == WAIT_OBJECT_0)
                    break;
                if (status != WAIT_TIMEOUT || wait == 99)
                    throw HRESULT(E_FAIL);
            }
            check(reader->result);
            if (reader->flags &
                (MF_SOURCE_READERF_ERROR | MF_SOURCE_READERF_ENDOFSTREAM | MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED))
                throw HRESULT(MF_E_INVALIDMEDIATYPE);
            auto sample = std::move(reader->sample);
            if (!sample)
                continue;
            vector<BYTE> b;
            try
            {
                b = unpack(sample.Get(), sub, wic.Get());
                failures = 0;
            }
            catch (HRESULT)
            {
                if (++failures >= 5)
                    throw;
                continue;
            }
            encoder.feed(makeSample((DWORD)b.size(), b.data()), {context, output});
        }
    }
    END
}
struct Endpoint
{
    ComPtr<IAudioClient> client;
    UINT32 capacity = 0;
    WORD channels = 2;
    void open(IMMDeviceEnumerator *devices, EDataFlow direction)
    {
        ComPtr<IMMDevice> device;
        check(devices->GetDefaultAudioEndpoint(direction, eConsole, &device));
        check(device->Activate(__uuidof(IAudioClient), CLSCTX_ALL, nullptr, (void **)client.GetAddressOf()));
        WAVEFORMATEX *mix = nullptr;
        check(client->GetMixFormat(&mix));
        if (direction == eCapture && mix->nChannels == 1)
            channels = 1;
        CoTaskMemFree(mix);
        WAVEFORMATEX fmt{WAVE_FORMAT_IEEE_FLOAT, channels, 48000, DWORD(48000 * channels * 4),
                         WORD(channels * 4),     32,       0};
        check(client->Initialize(AUDCLNT_SHAREMODE_SHARED,
                                 AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY, 400000,
                                 0, &fmt, nullptr));
        check(client->GetBufferSize(&capacity));
    }
    ~Endpoint()
    {
        if (client)
            client->Stop();
    }
};
API Sound(void *context, Active running, void (*exchange)(void *, float *, float *))
{
    try
    {
        Runtime rt;
        if (!running(context))
            return 0;
        ComPtr<IMMDeviceEnumerator> devices;
        check(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, IID_PPV_ARGS(&devices)));
        Endpoint mic, out;
        mic.open(devices.Get(), eCapture);
        out.open(devices.Get(), eRender);
        ComPtr<IAudioCaptureClient> capture;
        ComPtr<IAudioRenderClient> play;
        check(mic.client->GetService(IID_PPV_ARGS(&capture)));
        check(out.client->GetService(IID_PPV_ARGS(&play)));
        check(mic.client->Start());
        check(out.client->Start());
        // Twenty milliseconds of 48 kHz stereo, per direction.
        float input[1920]{}, output[1920]{};
        int used = 0, offset = 960;
        while (running(context))
        {
            UINT32 n = 0;
            check(capture->GetNextPacketSize(&n));
            while (n && running(context))
            {
                BYTE *p = nullptr;
                DWORD flags;
                check(capture->GetBuffer(&p, &n, &flags, nullptr, nullptr));
                for (UINT32 i = 0; i < n; i++)
                {
                    auto f = (float *)p;
                    bool silent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                    input[used++] = silent ? 0 : f[i * mic.channels];
                    input[used++] = silent ? 0 : f[i * mic.channels + mic.channels - 1];
                    if (used == 1920)
                    {
                        exchange(context, input, nullptr);
                        used = 0;
                    }
                }
                check(capture->ReleaseBuffer(n));
                check(capture->GetNextPacketSize(&n));
            }
            UINT32 queued;
            check(out.client->GetCurrentPadding(&queued));
            UINT target = min(960u, out.capacity);
            if (queued < target)
            {
                UINT frames = target - queued;
                BYTE *buf;
                check(play->GetBuffer(frames, &buf));
                for (UINT i = 0; i < frames; i++)
                {
                    if (offset == 960)
                    {
                        exchange(context, nullptr, output);
                        offset = 0;
                    }
                    ((float *)buf)[2 * i] = output[2 * offset];
                    ((float *)buf)[2 * i + 1] = output[2 * offset + 1];
                    offset++;
                }
                check(play->ReleaseBuffer(frames, 0));
            }
            Sleep(1);
        }
    }
    END
}
