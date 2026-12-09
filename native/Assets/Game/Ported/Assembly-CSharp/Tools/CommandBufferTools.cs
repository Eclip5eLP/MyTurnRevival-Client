// Ported from the 2.1 arm64 build (Tools.CommandBufferTools). All methods ported.
using Game.Manager;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tools
{
	public class CommandBufferTools
	{
		// Grabs the screen, downsamples it to half size and blurs it 2x2 times with the UI blur shader.
		public static RenderTexture ExcuteBlurEffect(int width, int height, out Material material)
		{
			Shader shader = AssetBundleManager.Instance.LoadAsset<Shader>(LoadConfigMgr.GetResourceCode("Shaders_UI_Blur_Shader"));
			material = new Material(shader);
			CommandBuffer commandBuffer = new CommandBuffer();
			commandBuffer.name = "GrabScreen";
			RenderTexture screen = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
			commandBuffer.Blit(BuiltinRenderTextureType.CurrentActive, screen);
			int halfWidth = width >> 1;
			int halfHeight = height >> 1;
			RenderTexture blur1 = RenderTexture.GetTemporary(halfWidth, halfHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
			RenderTexture blur2 = RenderTexture.GetTemporary(halfWidth, halfHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
			// REVIVAL 2026-12-09: on APIs whose textures start at the top (Vulkan, D3D11, Metal) the blurred background came out upside
			// down behind blur popups (Season Pass rewards; the original ran on GLES only). The copy is flipped back here.
			if (SystemInfo.graphicsUVStartsAtTop)
			{
				commandBuffer.Blit(screen, blur1, new Vector2(1f, -1f), new Vector2(0f, 1f));
			}
			else
			{
				commandBuffer.Blit(screen, blur1);
			}
			RenderTexture.ReleaseTemporary(screen);
			for (int i = 0; i < 2; i++)
			{
				commandBuffer.Blit(blur1, blur2, material);
				commandBuffer.Blit(blur2, blur1, material);
			}
			RenderTexture.ReleaseTemporary(blur2);
			Graphics.ExecuteCommandBuffer(commandBuffer);
			commandBuffer.Clear();
			commandBuffer.Dispose();
			return blur1;
		}
	}
}
