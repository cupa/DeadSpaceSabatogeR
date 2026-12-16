using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Jobs;
using DeadSpace.Formats.M3g;
using DeadSpace.Formats.Textures;
using UnityEngine;

namespace DeadSpace.Import
{
    /// <summary>Hook for the graphics options: lets a texture be upscaled/filtered before upload.</summary>
    public interface ITextureProcessor
    {
        DecodedImage Process(DecodedImage image);
    }

    /// <summary>
    /// Creates Unity textures for M3G images. Placeholder images in model files point at their real
    /// texture file through user parameter 900 (a path relative to the model), which is followed here.
    /// Textures are decoded once, mip-mapped, optionally block-compressed, and shared.
    /// <para>
    /// A texture can be asked for ahead of time (<see cref="Request"/>) and made over the following frames
    /// (<see cref="Pump"/>): decoded on a worker thread, upscaled on the GPU and mip-mapped (a few milliseconds on
    /// the main thread), DXT5-compressed by Burst jobs (<see cref="Dxt5Encoder"/>), then uploaded. A loading screen
    /// keeps moving that way. Asking for one that isn't ready (<see cref="Get"/>) finishes it at once.
    /// </para>
    /// </summary>
    public sealed class TextureLibrary : IDisposable
    {
        private const uint ExternalTextureParameter = 900;

        private readonly M3gAssetCache _models;
        private readonly Dictionary<string, Texture2D> _byFile = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<M3gImage2D, Texture2D> _embedded = new();

        public ITextureProcessor Processor { get; set; }

        /// <summary>Images that replace the game's own (the Texture overrides option), or null.</summary>
        public TextureOverrides Overrides { get; set; }

        /// <summary>The override for a texture file or for an image inside a file, if one was given.</summary>
        private string OverrideFor(M3gImage2D image, string filePath, string modelPath)
        {
            if (Overrides == null || Overrides.Count == 0) return null;
            if (filePath != null)
                return Overrides.TryGet(TextureOverrides.KeyFor(filePath), out var file) ||
                       Overrides.TryGet(TextureOverrides.KeyFor(filePath, 0), out file) ? file : null;
            if (modelPath == null || image == null) return null;
            var index = ImageIndex(image, modelPath);
            return index >= 0 && Overrides.TryGet(TextureOverrides.KeyFor(modelPath, index), out var embedded) ? embedded : null;
        }

        /// <summary>An image's number among the real (non-placeholder) images of its file.</summary>
        private int ImageIndex(M3gImage2D image, string modelPath)
        {
            var file = _models.Get(modelPath);
            if (file == null) return -1;
            var index = 0;
            foreach (var candidate in file.OfType<M3gImage2D>())
            {
                if (candidate.IsPlaceholder) continue;
                if (candidate == image) return index;
                index++;
            }
            return -1;
        }

        /// <summary>
        /// An override image as a texture, now: mip-mapped and block-compressed like the game's own, without
        /// upscaling (it is the size it was made).
        /// </summary>
        private Texture2D MakeOverride(string file, string name)
        {
            var texture = LoadOverride(file, name);
            if (texture == null) return null;
            if (!Compress || texture.width % 4 != 0 || texture.height % 4 != 0) return Seal(texture);
            if (!CanEncode) return SealCompressedByUnity(texture);
            var job = StartCompression(texture);
            job.Handle.Complete();
            return job.Finish();
        }

        private Texture2D LoadOverride(string file, string name)
        {
            var texture = TextureOverrides.Load(file, mips: true);
            if (texture == null) return null;
            texture.name = name;
            texture.wrapMode = TextureWrapMode.Repeat;
            texture.filterMode = FilterMode.Trilinear;
            texture.anisoLevel = AnisotropicLevel;
            texture.Apply(updateMipmaps: true, makeNoLongerReadable: false);
            return texture;
        }

        /// <summary>Whether a game file exists (for optional textures such as specular masks).</summary>
        public Func<string, bool> FileExists { get; set; }

        /// <summary>Block-compress textures (BC1/BC3) after decoding. Saves VRAM at a small quality cost.</summary>
        public bool Compress { get; set; } = true;

        public int AnisotropicLevel { get; set; } = 8;

        /// <summary>
        /// The "Texture upscaling" option: 1 keeps the game's own resolution; 2 or 4 draws each texture that many times
        /// larger on the GPU through <see cref="UpscaleMaterial"/> (bicubic, sharpened without ringing; see
        /// DeadSpaceUpscale.shader), at most <see cref="MaxUpscaledSize"/> on a side. Set before textures load.
        /// </summary>
        public int UpscaleFactor { get; set; } = 1;

        public Material UpscaleMaterial { get; set; }

        public const int MaxUpscaledSize = 2048;

        public TextureLibrary(M3gAssetCache models)
        {
            _models = models;
        }

        /// <summary>Returns the texture for an image referenced from <paramref name="modelPath"/>, or null.</summary>
        public Texture2D Get(M3gImage2D image, string modelPath)
        {
            if (image == null) return null;

            var external = ExternalPath(image, modelPath);
            if (external != null) return GetFile(external);

            if (image.IsPlaceholder || image.Pixels == null) return null;
            if (modelPath != null) _embeddedModel[image] = modelPath;
            if (_embedded.TryGetValue(image, out var texture)) return texture;
            if (_pending.TryGetValue(image, out var pending)) return Finish(pending);
            var replacement = OverrideFor(image, null, modelPath);
            _embedded[image] = texture = (replacement != null ? MakeOverride(replacement, image.Name ?? "embedded") : null)
                                         ?? Create(DecodedImage.FromM3g(image), image.Name ?? "embedded");
            return texture;
        }

        /// <summary>
        /// Starts making the texture for an image (and, for a texture file, its specular mask) if it isn't made or
        /// on its way. True when it is ready now.
        /// </summary>
        public bool Request(M3gImage2D image, string modelPath)
        {
            if (image == null) return true;
            var external = ExternalPath(image, modelPath);
            if (external != null) return RequestFile(external) & RequestFile(SpecPathFor(external), optional: true);
            if (image.IsPlaceholder || image.Pixels == null) return true;
            if (modelPath != null) _embeddedModel[image] = modelPath;
            if (_embedded.ContainsKey(image)) return true;
            if (!_pending.ContainsKey(image)) Enqueue(image, image, image.Name ?? "embedded", null, OverrideFor(image, null, modelPath));
            return false;
        }

        /// <summary>As <see cref="Request"/> for a texture file ("textures/texture_slasher.m3g").</summary>
        public bool RequestFile(string path, bool optional = false)
        {
            if (string.IsNullOrEmpty(path)) return true;
            path = AssetPaths.Normalize(path);
            if (_byFile.ContainsKey(path) || _missing.Contains(path)) return true;
            if (_pending.ContainsKey(path)) return false;
            if (optional && (FileExists == null || !FileExists(path)))
            {
                _missing.Add(path);
                return true;
            }
            var image = FileImage(path);
            if (image == null) return true; // GetFile reports it and remembers it as missing
            Enqueue(path, image, path, path, OverrideFor(image, path, null));
            return false;
        }

        /// <summary>Textures asked for and not made yet.</summary>
        public bool HasPending => _pending.Count > 0;

        /// <summary>The specular mask SpecularMaps looks for beside a texture file ("…_spec.m3g").</summary>
        private static string SpecPathFor(string path)
        {
            var dot = path.LastIndexOf(".m3g", StringComparison.OrdinalIgnoreCase);
            if (dot <= 0 || path.EndsWith("_spec.m3g", StringComparison.OrdinalIgnoreCase)) return null;
            return path.Substring(0, dot) + "_spec.m3g";
        }

        /// <summary>Returns the texture stored in a texture file such as "textures/texture_slasher.m3g".</summary>
        public Texture2D GetFile(string path)
        {
            path = AssetPaths.Normalize(path);
            if (_byFile.TryGetValue(path, out var texture)) return texture;
            if (_pending.TryGetValue(path, out var pending)) return Finish(pending);

            var image = FileImage(path);
            var replacement = image != null ? OverrideFor(image, path, null) : null;
            texture = image == null ? null
                : (replacement != null ? MakeOverride(replacement, path) : null) ?? Create(DecodedImage.FromM3g(image), path);
            // The *_dynamic_text textures are drawn by the engine at run time (DynamicTextTextures stands in).
            if (texture == null && !path.Contains("_dynamic_text")) Debug.LogWarning($"Texture '{path}' not found.");
            _byFile[path] = texture;
            return texture;
        }

        private M3gImage2D FileImage(string path)
        {
            foreach (var candidate in _models.Get(path)?.OfType<M3gImage2D>() ?? Array.Empty<M3gImage2D>())
                if (!candidate.IsPlaceholder) return candidate;
            return null;
        }

        // ---- making them again in play (the Texture upscaling or overrides option changed in a level) ----

        // The textures in use when a rebuild began, by key: what the rebuilt ones replace.
        private Dictionary<string, Texture2D> _liveByFile;
        private Dictionary<M3gImage2D, Texture2D> _liveEmbedded;
        // Which model each embedded image came from (its override's name).
        private readonly Dictionary<M3gImage2D, string> _embeddedModel = new();
        // Replaced textures, kept until the level goes: a few parts hold their own reference to one (the RIG's
        // health bar, the stasis gauge) and would otherwise show nothing.
        private readonly List<Texture2D> _retired = new();

        /// <summary>Textures are being made again for new settings (<see cref="BeginRebuild"/>).</summary>
        public bool IsRebuilding => _liveByFile != null;

        /// <summary>
        /// Starts making every texture made so far again with new settings, in the background through
        /// <see cref="Pump"/>, while the ones in use stay in use. Started again while one is running, it starts over
        /// from the textures in use. <see cref="FinishRebuild"/> hands over the replacements.
        /// </summary>
        public void BeginRebuild(int upscaleFactor, TextureOverrides overrides)
        {
            foreach (var pending in _pending.Values) pending.Abandon();
            _pending.Clear();
            _queue.Clear();
            if (_liveByFile == null)
            {
                _liveByFile = new Dictionary<string, Texture2D>(_byFile, StringComparer.OrdinalIgnoreCase);
                _liveEmbedded = new Dictionary<M3gImage2D, Texture2D>(_embedded);
            }
            else
            {
                // An earlier rebuild's textures that were never put in use.
                var live = new HashSet<Texture2D>(_liveByFile.Values);
                live.UnionWith(_liveEmbedded.Values);
                foreach (var t in _byFile.Values) if (t != null && !live.Contains(t)) Destroy(t);
                foreach (var t in _embedded.Values) if (t != null && !live.Contains(t)) Destroy(t);
            }
            UpscaleFactor = upscaleFactor;
            Overrides = overrides;
            _byFile.Clear();
            _embedded.Clear();
            foreach (var (path, texture) in _liveByFile)
            {
                var image = texture != null ? FileImage(path) : null;
                if (image == null) _byFile[path] = texture;
                else Enqueue(path, image, path, path, OverrideFor(image, path, null));
            }
            foreach (var (image, texture) in _liveEmbedded)
            {
                if (texture == null) _embedded[image] = null;
                else Enqueue(image, image, image.Name ?? "embedded", null,
                    OverrideFor(image, null, _embeddedModel.TryGetValue(image, out var model) ? model : null));
            }
        }

        /// <summary>
        /// Once a rebuild has made everything: each texture it replaces paired with its replacement (to put into the
        /// materials). Null while it is still working, or when none is running.
        /// </summary>
        public Dictionary<Texture, Texture> FinishRebuild()
        {
            if (_liveByFile == null || _pending.Count > 0) return null;
            var replaced = new Dictionary<Texture, Texture>();
            foreach (var (path, old) in _liveByFile)
            {
                if (old == null) continue;
                if (_byFile.TryGetValue(path, out var now) && now != null && now != old) replaced[old] = now;
                else _byFile[path] = old;
            }
            foreach (var (image, old) in _liveEmbedded)
            {
                if (old == null) continue;
                if (_embedded.TryGetValue(image, out var now) && now != null && now != old) replaced[old] = now;
                else _embedded[image] = old;
            }
            foreach (var old in replaced.Keys) _retired.Add((Texture2D)old);
            _liveByFile = null;
            _liveEmbedded = null;
            return replaced;
        }

        /// <summary>Frees the textures a rebuild replaced (as a level goes, when nothing holds them any more).</summary>
        public void ReleaseRetired()
        {
            foreach (var t in _retired) Destroy(t);
            _retired.Clear();
        }

        public void Dispose()
        {
            ReleaseRetired();
            foreach (var pending in _pending.Values) pending.Abandon();
            _pending.Clear();
            _queue.Clear();
            var all = new HashSet<Texture2D>(_byFile.Values);
            all.UnionWith(_embedded.Values);
            if (_liveByFile != null)
            {
                all.UnionWith(_liveByFile.Values);
                all.UnionWith(_liveEmbedded.Values);
                _liveByFile = null;
                _liveEmbedded = null;
            }
            foreach (var t in all) Destroy(t);
            _byFile.Clear();
            _embedded.Clear();
        }

        private static string ExternalPath(M3gImage2D image, string modelPath)
        {
            if (!image.UserParameters.TryGetValue(ExternalTextureParameter, out var raw)) return null;
            var relative = Encoding.UTF8.GetString(raw).TrimEnd('\0');
            return AssetPaths.Normalize(relative, AssetPaths.Directory(AssetPaths.Normalize(modelPath)));
        }

        private Texture2D Create(DecodedImage image, string name)
        {
            if (Processor != null) image = Processor.Process(image);
            var staged = Stage(image, name);
            if (!WillCompress(image)) return Seal(staged);
            if (!CanEncode) return SealCompressedByUnity(staged);
            var job = StartCompression(staged);
            job.Handle.Complete();
            return job.Finish();
        }

        // ---- the staged pipeline ----

        // At most this many decodes on worker threads, and this many textures between staging and upload, at once.
        private static readonly int MaxDecoding = Mathf.Clamp(SystemInfo.processorCount - 1, 1, 6);
        private const int MaxCompressing = 3;

        private readonly Dictionary<object, Pending> _pending = new();
        private readonly List<Pending> _queue = new();
        private readonly HashSet<string> _missing = new(StringComparer.OrdinalIgnoreCase);

        private static bool CanEncode => SystemInfo.SupportsTextureFormat(TextureFormat.DXT5);

        private bool WillCompress(DecodedImage image) => Compress && image.Width % 4 == 0 && image.Height % 4 == 0;

        private void Enqueue(object key, M3gImage2D image, string name, string filePath, string overrideFile = null)
        {
            var pending = new Pending { Key = key, Image = image, Name = name, FilePath = filePath, OverrideFile = overrideFile };
            _pending[key] = pending;
            _queue.Add(pending);
        }

        /// <summary>
        /// Moves asked-for textures along: starts decodes, stages decoded ones on the GPU and hands them to the
        /// compressor, and uploads the compressed ones, for about <paramref name="budgetSeconds"/> of main-thread time.
        /// </summary>
        public void Pump(float budgetSeconds)
        {
            if (_queue.Count == 0) return;
            var started = Time.realtimeSinceStartup;
            int decoding = 0, compressing = 0;
            foreach (var p in _queue)
            {
                if (p.Stage == Pending.Step.Decoding) decoding++;
                else if (p.Stage == Pending.Step.Compressing) compressing++;
            }
            for (var i = 0; i < _queue.Count; i++)
            {
                var p = _queue[i];
                switch (p.Stage)
                {
                    // An override is read from its image file here (the image decoders want the main thread),
                    // then compressed with the game's own textures.
                    case Pending.Step.Queued when p.OverrideFile != null:
                        if (Time.realtimeSinceStartup - started > budgetSeconds || compressing >= MaxCompressing) break;
                        var loaded = LoadOverride(p.OverrideFile, p.Name);
                        if (loaded == null)
                        {
                            p.OverrideFile = null; // the game's own, next time round
                            break;
                        }
                        if (Compress && CanEncode && loaded.width % 4 == 0 && loaded.height % 4 == 0)
                        {
                            p.Job = StartCompression(loaded);
                            p.Stage = Pending.Step.Compressing;
                            compressing++;
                        }
                        else
                        {
                            Store(p, Seal(loaded));
                            i = Done(p, i);
                        }
                        break;
                    case Pending.Step.Queued when decoding < MaxDecoding:
                        var processor = Processor;
                        var image = p.Image;
                        p.Decode = Task.Run(() =>
                        {
                            var decoded = DecodedImage.FromM3g(image);
                            return processor != null ? processor.Process(decoded) : decoded;
                        });
                        p.Stage = Pending.Step.Decoding;
                        decoding++;
                        break;
                    case Pending.Step.Decoding when p.Decode.IsCompleted && compressing < MaxCompressing:
                        if (Time.realtimeSinceStartup - started > budgetSeconds) break;
                        decoding--;
                        StageDecoded(p);
                        if (p.Stage == Pending.Step.Compressing) compressing++;
                        else i = Done(p, i);
                        break;
                    case Pending.Step.Compressing when p.Job.Handle.IsCompleted:
                        if (Time.realtimeSinceStartup - started > budgetSeconds) break;
                        p.Job.Handle.Complete();
                        Store(p, p.Job.Finish());
                        compressing--;
                        i = Done(p, i);
                        break;
                }
            }
        }

        private int Done(Pending p, int index)
        {
            _queue.RemoveAt(index);
            _pending.Remove(p.Key);
            return index - 1;
        }

        /// <summary>The decoded image onto the GPU (upscaled, mip-mapped) and on to the compressor, or straight in.</summary>
        private void StageDecoded(Pending p)
        {
            DecodedImage decoded;
            try
            {
                decoded = p.Decode.Result;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Texture '{p.Name}' could not be decoded: {e.GetBaseException().Message}");
                Store(p, null);
                p.Stage = Pending.Step.Done;
                return;
            }
            var staged = Stage(decoded, p.Name);
            if (!WillCompress(decoded))
            {
                Store(p, Seal(staged));
                p.Stage = Pending.Step.Done;
            }
            else if (!CanEncode)
            {
                Store(p, SealCompressedByUnity(staged));
                p.Stage = Pending.Step.Done;
            }
            else
            {
                p.Job = StartCompression(staged);
                p.Stage = Pending.Step.Compressing;
            }
        }

        /// <summary>Finishes an asked-for texture now (something needs it this frame).</summary>
        private Texture2D Finish(Pending p)
        {
            var index = _queue.IndexOf(p);
            if (p.Stage == Pending.Step.Queued && p.OverrideFile != null)
            {
                var made = MakeOverride(p.OverrideFile, p.Name);
                if (made != null)
                {
                    Store(p, made);
                    if (index >= 0) Done(p, index);
                    return p.Result;
                }
                p.OverrideFile = null;
            }
            if (p.Stage == Pending.Step.Queued)
            {
                var decoded = DecodedImage.FromM3g(p.Image);
                p.Decode = Task.FromResult(Processor != null ? Processor.Process(decoded) : decoded);
                p.Stage = Pending.Step.Decoding;
            }
            if (p.Stage == Pending.Step.Decoding)
            {
                p.Decode.Wait();
                StageDecoded(p);
            }
            if (p.Stage == Pending.Step.Compressing)
            {
                p.Job.Handle.Complete();
                Store(p, p.Job.Finish());
            }
            if (index >= 0) Done(p, index);
            return p.Result;
        }

        private void Store(Pending p, Texture2D texture)
        {
            p.Result = texture;
            if (p.FilePath != null)
            {
                if (texture == null && !p.FilePath.Contains("_dynamic_text")) Debug.LogWarning($"Texture '{p.FilePath}' not found.");
                _byFile[p.FilePath] = texture;
            }
            else _embedded[p.Image] = texture;
        }

        /// <summary>The image as a readable, mip-mapped RGBA32 texture (upscaled for the option).</summary>
        private Texture2D Stage(DecodedImage image, string name)
        {
            var upscale = UpscaleFactor > 1 && UpscaleMaterial != null && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            var texture = NewTexture(image.Width, image.Height, name, mips: true);
            texture.SetPixelData(image.Rgba, 0);
            texture.Apply(updateMipmaps: !upscale, makeNoLongerReadable: false);
            if (!upscale) return texture;
            var larger = Upscale(texture);
            Destroy(texture);
            return larger;
        }

        private static Texture2D Seal(Texture2D staged)
        {
            staged.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return staged;
        }

        private static Texture2D SealCompressedByUnity(Texture2D staged)
        {
            staged.Compress(highQuality: true);
            return Seal(staged);
        }

        private Compression StartCompression(Texture2D staged)
        {
            var mips = staged.mipmapCount;
            var texels = 0;
            for (var mip = 0; mip < mips; mip++)
            {
                var (w, h) = Dxt5Encoder.MipSize(staged.width, staged.height, mip);
                texels += w * h;
            }
            var pixels = new NativeArray<Color32>(texels, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var offset = 0;
            for (var mip = 0; mip < mips; mip++)
            {
                var level = staged.GetPixelData<Color32>(mip);
                NativeArray<Color32>.Copy(level, 0, pixels, offset, level.Length);
                offset += level.Length;
            }
            var output = new NativeArray<byte>(Dxt5Encoder.Size(staged.width, staged.height, mips), Allocator.Persistent,
                NativeArrayOptions.UninitializedMemory);
            var job = new Compression
            {
                Width = staged.width,
                Height = staged.height,
                Mips = mips,
                Name = staged.name,
                Pixels = pixels,
                Output = output,
                Library = this,
            };
            Destroy(staged);
            job.Handle = Dxt5Encoder.Schedule(pixels, job.Width, job.Height, mips, output);
            return job;
        }

        private sealed class Compression
        {
            public int Width, Height, Mips;
            public string Name;
            public NativeArray<Color32> Pixels;
            public NativeArray<byte> Output;
            public JobHandle Handle;
            public TextureLibrary Library;

            /// <summary>Uploads the compressed chain (the job must be complete).</summary>
            public Texture2D Finish()
            {
                var texture = new Texture2D(Width, Height, TextureFormat.DXT5, Mips, linear: false)
                {
                    name = Name,
                    wrapMode = TextureWrapMode.Repeat,
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = Library.AnisotropicLevel,
                };
                texture.LoadRawTextureData(Output);
                texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                Release();
                return texture;
            }

            public void Release()
            {
                if (Pixels.IsCreated) Pixels.Dispose();
                if (Output.IsCreated) Output.Dispose();
            }
        }

        private sealed class Pending
        {
            public enum Step { Queued, Decoding, Compressing, Done }

            public object Key;
            public M3gImage2D Image;
            public string Name, FilePath, OverrideFile;
            public Step Stage;
            public Task<DecodedImage> Decode;
            public Compression Job;
            public Texture2D Result;

            public void Abandon()
            {
                if (Stage != Step.Compressing) return;
                Job.Handle.Complete();
                Job.Release();
            }
        }

        private Texture2D NewTexture(int width, int height, string name, bool mips) =>
            new(width, height, TextureFormat.RGBA32, mipChain: mips, linear: false)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = AnisotropicLevel,
            };

        /// <summary>The source drawn <see cref="UpscaleFactor"/> times larger on the GPU and read back, mip-mapped.</summary>
        private Texture2D Upscale(Texture2D source) => Upscale(source, UpscaleFactor, MaxUpscaledSize, mips: true);

        /// <summary>
        /// Menu and HUD art for the Upscaling option: an atlas page drawn <see cref="UiUpscaleFactor"/> times larger
        /// with the same filter, so it stays crisp on large screens. The layouts draw it several times its size at
        /// 1080p and up, so it never needs mip levels. Null when upscaling is off (or can't be done here).
        /// </summary>
        public Texture2D UpscaleUi(Texture2D page)
        {
            if (UpscaleFactor <= 1 || UpscaleMaterial == null || page == null ||
                SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return null;
            var result = Upscale(page, UiUpscaleFactor, MaxUiUpscaledSize, mips: false);
            result.wrapMode = TextureWrapMode.Clamp;
            result.filterMode = FilterMode.Bilinear;
            result.anisoLevel = 0;
            return result;
        }

        /// <summary>
        /// Menu art goes up 2x whichever upscaling is chosen: 4x would hold some 900 MB of uncompressed atlas pages
        /// for little more sharpness.
        /// </summary>
        public const int UiUpscaleFactor = 2;
        public const int MaxUiUpscaledSize = 4096;

        private Texture2D Upscale(Texture2D source, int factor, int maxSize, bool mips)
        {
            while (factor > 1 && Mathf.Max(source.width, source.height) * factor > maxSize) factor /= 2;
            var width = source.width * Mathf.Max(1, factor);
            var height = source.height * Mathf.Max(1, factor);
            // The shader takes its own taps from the texel centres; tiling textures wrap round their edges.
            source.filterMode = FilterMode.Point;
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
            Graphics.Blit(source, target, UpscaleMaterial);
            var active = RenderTexture.active;
            RenderTexture.active = target;
            var result = NewTexture(width, height, source.name, mips);
            result.ReadPixels(new Rect(0, 0, width, height), 0, 0, recalculateMipMaps: false);
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(target);
            result.Apply(updateMipmaps: mips, makeNoLongerReadable: false);
            return result;
        }

        private static void Destroy(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
