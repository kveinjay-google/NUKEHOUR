using Foundation;
using ImageIO;
using OpenRA;
using UIKit;

namespace OpenRA.iOS;

// Decode small artwork directly: resizing a full-size UIImage still incurs its
// original allocation. Text remains native UIKit text at the device resolution.
static class IosNativeArtwork
{
	public static UIImage? Load(string path)
	{
		if (!File.Exists(path)) return null;
		if (!IosMemoryPolicy.Current.LowMemory) return UIImage.FromFile(path);

		using var url = NSUrl.FromFilename(path);
		using var source = CGImageSource.FromUrl(url, new CGImageOptions { ShouldCache = false });
		if (source == null) return null;
		using var image = source.CreateThumbnail(0, new CGImageThumbnailOptions
		{
			CreateThumbnailFromImageAlways = true,
			CreateThumbnailWithTransform = true,
			MaxPixelSize = 1024,
			ShouldCache = false,
		});
		// Missing decorative art must not trigger a full-resolution fallback.
		return image == null ? null : UIImage.FromImage(image);
	}
}
