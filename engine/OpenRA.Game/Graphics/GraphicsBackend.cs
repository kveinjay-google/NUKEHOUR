namespace OpenRA
{
	public interface INativeGraphicsWindow
	{
		GraphicsBackend GraphicsBackend { get; }
		bool IsFrameReady { get; }
	}

	// Persisted independently of GLProfile so existing settings remain valid.
	public enum GraphicsBackend
	{
		Automatic,
		OpenGL,
		Metal
	}
}
