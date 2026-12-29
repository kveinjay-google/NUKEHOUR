// Copyright 2026 Nuke Hour contributors. GPL-3.0-or-later.
using System;
using System.Collections.Generic;
using System.IO;
using OpenRA.FileFormats;
using OpenRA.Graphics;

namespace OpenRA.Mods.Common.Widgets.Logic
{
 // The modal owns these textures. Invalid optional artwork must never prevent selection.
 public sealed class LobbyModPreviews : IDisposable
 {
  readonly List<SheetBuilder> sheets = new();
  long pixels;
  public static bool TryReadDimensions(byte[] header, out int width, out int height)
  {
   width=height=0;
   if(header==null || header.Length<24) return false;
   var signature=new byte[]{137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82};
   for(var i=0;i<signature.Length;i++) if(header[i]!=signature[i]) return false;
   long Read(int offset)=>(long)header[offset]<<24 | (long)header[offset+1]<<16 | (long)header[offset+2]<<8 | header[offset+3];
   var w=Read(16);var h=Read(20);
   if(w<1 || h<1 || w>2048 || h>2048) return false;
   width=(int)w;height=(int)h;return true;
  }
  public Sprite Load(string path)
  {
   if(string.IsNullOrEmpty(path)) return null;
   SheetBuilder sheet=null;
   try
   {
    using var stream=File.OpenRead(path);
    if(stream.Length<24 || stream.Length>8*1024*1024) return null;
    var header=new byte[24];
    if(stream.Read(header,0,header.Length)!=header.Length || !TryReadDimensions(header,out var width,out var height)) return null;
    var side=1;
    while(side<Math.Max(width,height)) side*=2;
    if(pixels+(long)side*side>8*1024*1024) return null;
    // Reject oversized/truncated chunk claims before the decoder allocates them.
    stream.Position=8;
    while(stream.Position<stream.Length)
    {
     var chunk=new byte[8];
     if(stream.Read(chunk,0,8)!=8) return null;
     var length=(long)chunk[0]<<24 | (long)chunk[1]<<16 | (long)chunk[2]<<8 | chunk[3];
     if(length>stream.Length-stream.Position-4) return null;
     stream.Position+=length+4;
    }
    stream.Position=0;
    var png=new Png(stream);
    sheet=new SheetBuilder(SheetType.BGRA,side,0);
    var sprite=sheet.Add(png);
    foreach(var item in sheet.AllSheets) { item.ReleaseBuffer();item.GetTexture().ScaleFilter=TextureScaleFilter.Linear; }
    sheets.Add(sheet);pixels+=(long)side*side;return sprite;
   }
   catch(Exception error) when(error is IOException || error is UnauthorizedAccessException || error is InvalidDataException || error is ArgumentException || error is IndexOutOfRangeException || error is OverflowException || error is InvalidOperationException)
   {
    sheet?.Dispose();
    Log.Write("debug",$"Mod preview unavailable: {error.GetType().Name}: {error.Message}");
    return null;
   }
  }
  public void Dispose() { foreach(var sheet in sheets) sheet.Dispose();sheets.Clear();pixels=0; }
 }
}
