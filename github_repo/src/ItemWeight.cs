using System;
using System.Collections.Generic;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// How heavy a whole item is: the textures and models of the item itself and everything on it (attachments,
	/// modular parts, a bag's contents), each one counted once, game items as well as mod items. Read from the item
	/// while it is shown; kept with the stored item, so it can decide next time whether to show it as a picture.
	/// Sounds and scripts are not counted.
	/// </summary>
	internal static class ItemWeight
	{
		// Texture slots of the game's shaders (Alloy: _SpecTex, _IncandescenceMap ...) and Unity's standard ones
		private static readonly string[] TexNames =
		{
			"_MainTex", "_SpecTex", "_BumpMap", "_IncandescenceMap", "_EmissionMap", "_MetallicGlossMap", "_SpecGlossMap",
			"_OcclusionMap", "_ParallaxMap", "_DetailMask", "_DetailAlbedoMap", "_DetailNormalMap", "_DetailMaterialMap",
			"_TeamColorMaskMap", "_DecalTex", "_BaseColorMap", "_BaseMap", "_MaskTex", "_ReticleTex", "_Reticle2Tex",
			"_RimTex", "_DissolveTex", "_Emission2Map", "_MainTex2", "_BumpMap2", "_SpecTex2", "_NoiseTex", "_ThermalHeatMap"
		};
		private static int[] _ids;

		public struct Result
		{
			public long Bytes, TexBytes, MeshBytes;
			public int Textures, Meshes;
		}

		public static Result Measure(List<GameObject> roots)
		{
			if (_ids == null)
			{
				_ids = new int[TexNames.Length];
				for (int i = 0; i < TexNames.Length; i++) _ids[i] = Shader.PropertyToID(TexNames[i]);
			}
			HashSet<Texture> tex = new HashSet<Texture>();
			HashSet<Mesh> meshes = new HashSet<Mesh>();
			HashSet<Material> mats = new HashSet<Material>();
			foreach (GameObject root in roots)
			{
				if (root == null) continue;
				foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
				{
					if (r == null) continue;
					MeshRenderer mr = r as MeshRenderer;
					SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
					if (mr != null) { MeshFilter mf = r.GetComponent<MeshFilter>(); if (mf != null && mf.sharedMesh != null) meshes.Add(mf.sharedMesh); }
					else if (smr != null && smr.sharedMesh != null) meshes.Add(smr.sharedMesh);
					foreach (Material m in r.sharedMaterials) if (m != null) mats.Add(m);
				}
			}
			foreach (Material m in mats)
			{
				for (int i = 0; i < _ids.Length; i++)
				{
					if (!m.HasProperty(_ids[i])) continue;
					Texture t = m.GetTexture(_ids[i]);
					if (t != null) tex.Add(t);
				}
			}
			Result res = new Result { Textures = tex.Count, Meshes = meshes.Count };
			// worked out from sizes and formats: the game (a release build) does not report what each object takes
			foreach (Texture t in tex) res.TexBytes += TextureBytes(t);
			foreach (Mesh m in meshes) res.MeshBytes += MeshBytes(m);
			res.Bytes = res.TexBytes + res.MeshBytes;
			return res;
		}

		/// <summary>A texture's data: width x height x bytes per pixel of its format, a third more with mip maps.</summary>
		private static long TextureBytes(Texture t)
		{
			try
			{
				int w = t.width, h = t.height;
				if (w <= 0 || h <= 0) return 0;
				double bpp = 4.0, faces = 1.0;
				bool mips = false;
				Texture2D t2 = t as Texture2D;
				Cubemap cm = t as Cubemap;
				if (t2 != null) { bpp = Bpp(t2.format); mips = t2.mipmapCount > 1; }
				else if (cm != null) { bpp = Bpp(cm.format); mips = cm.mipmapCount > 1; faces = 6.0; }
				double b = (double)w * h * bpp * faces;
				if (mips) b *= 4.0 / 3.0;
				return (long)b;
			}
			catch (Exception) { return 0; }
		}

		private static double Bpp(TextureFormat f)
		{
			switch (f)
			{
				case TextureFormat.DXT1:
				case TextureFormat.DXT1Crunched:
				case TextureFormat.BC4:
				case TextureFormat.ETC_RGB4:
				case TextureFormat.ETC2_RGB:
				case TextureFormat.ETC2_RGBA1:
				case TextureFormat.PVRTC_RGB4:
				case TextureFormat.PVRTC_RGBA4:
				case TextureFormat.EAC_R:
					return 0.5;
				case TextureFormat.DXT5:
				case TextureFormat.DXT5Crunched:
				case TextureFormat.BC5:
				case TextureFormat.BC6H:
				case TextureFormat.BC7:
				case TextureFormat.ETC2_RGBA8:
				case TextureFormat.EAC_RG:
				case TextureFormat.Alpha8:
					return 1.0;
				case TextureFormat.RGB565:
				case TextureFormat.ARGB4444:
				case TextureFormat.RGBA4444:
				case TextureFormat.R16:
				case TextureFormat.RHalf:
					return 2.0;
				case TextureFormat.RGBAHalf:
				case TextureFormat.RGFloat:
					return 8.0;
				case TextureFormat.RGBAFloat:
					return 16.0;
				default:
					return 4.0; // RGBA32, RGB24 (kept as 32 bit), RFloat, RGHalf, ...
			}
		}

		/// <summary>A model's data, about: position, normal, tangent, two UV sets and color per vertex, and its triangles.</summary>
		private static long MeshBytes(Mesh m)
		{
			try { return (long)m.vertexCount * 72L; }
			catch (Exception) { return 0; }
		}
	}
}
