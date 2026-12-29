using System;
using System.Collections.Generic;
using System.IO;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets.Logic
{
 // Retail pixels remain in user-imported archives. Only the cropped flags enter
 // this room-owned atlas; no retail PNG is added to an application package.
 public sealed class LobbyCountryFlags : IDisposable
 {
  public static readonly IReadOnlyDictionary<string,string> Sources = new Dictionary<string,string>(StringComparer.Ordinal)
  {
   ["america"]="ls640ustates.shp", ["korea"]="ls640korea.shp",
   ["france"]="ls640france.shp", ["germany"]="ls640germany.shp",
   ["england"]="ls640ukingdom.shp", ["russia"]="ls640russia.shp",
   ["cuba"]="ls640cuba.shp", ["libya"]="ls640libya.shp", ["iraq"]="ls640iraq.shp"
  };
  public static bool HasFlagRegion(int width,int height) => width==640 && height==480;
  readonly Dictionary<string,Sprite> sprites=new(StringComparer.Ordinal);
  SheetBuilder atlas;
  bool disposed;
  public LobbyCountryFlags(ModData modData)
  {
   var fs=modData.DefaultFileSystem;
   if(!fs.Exists("mpls.pal")) return;
   using var paletteStream=fs.Open("mpls.pal");
   var palette=new ImmutablePalette(paletteStream,Array.Empty<int>(),Array.Empty<int>());
   foreach(var source in Sources)
   {
    if(!fs.Exists(source.Value)) continue;
    try
    {
     using var stream=fs.Open(source.Value);
     var frames=FrameLoader.GetFrames(stream,modData.SpriteLoaders,source.Value,out _);
     if(frames.Length!=1) continue;
     var frame=frames[0];
     if(frame.Type!=SpriteFrameType.Indexed8 || !HasFlagRegion(frame.Size.Width,frame.Size.Height) || frame.Data.Length!=640*480) continue;
     const int width=194,height=101;
     var pixels=new byte[width*height*4];
     for(var y=0;y<height;y++)
      for(var x=0;x<width;x++)
      {
       var color=palette[frame.Data[(y+318)*640+x+390]];
       var p=4*(y*width+x);
       pixels[p]=(byte)color;pixels[p+1]=(byte)(color>>8);pixels[p+2]=(byte)(color>>16);pixels[p+3]=255;
      }
     atlas??=new SheetBuilder(SheetType.BGRA,512);
     sprites.Add(source.Key,atlas.Add(pixels,SpriteFrameType.Bgra32,new Size(width,height)));
    }
    catch(Exception error) when(error is IOException || error is InvalidDataException || error is ArgumentException || error is IndexOutOfRangeException)
    {
     Log.Write("debug",$"Lobby flag unavailable: {source.Key}: {error.GetType().Name}");
    }
   }
   if(atlas!=null)
    foreach(var sheet in atlas.AllSheets) { sheet.ReleaseBuffer();sheet.GetTexture().ScaleFilter=TextureScaleFilter.Linear; }
  }
  public Sprite Resolve(string collection,string image)
  {
   if(disposed) throw new ObjectDisposedException(nameof(LobbyCountryFlags));
   return collection=="flags" && sprites.TryGetValue(image,out var sprite) ? sprite : ChromeProvider.GetImage(collection,image);
  }
  public void Dispose()
  {
   if(disposed) return;
   disposed=true; sprites.Clear();atlas?.Dispose();atlas=null;
  }
 }
}
