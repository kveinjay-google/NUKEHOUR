using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic.Ingame;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	public static class HeroPortraitCatalog
	{
		public static readonly string[] Identities = { "arnd", "stln", "clnt", "tany", "boris", "yuripr" };
		public static string Identity(string name)
		{
			if (string.IsNullOrEmpty(name)) return null;
			name = name.ToLowerInvariant();
			if (name.StartsWith("republic-",StringComparison.Ordinal)) name = name[9..];
			if (name.EndsWith(".skirmish",StringComparison.Ordinal)) name = name[..^9];
			return Identities.Contains(name) ? name : null;
		}
	}

	public sealed class HeroPortraitsWidget : Widget, ISupportPowerHeader
	{
		public sealed class Member
		{
			public Actor Hero { get; }
			public Actor Target { get; }
			public Member(Actor hero, Actor target) { Hero=hero; Target=target; }
		}
		readonly World world;
		readonly WorldRenderer renderer;
		readonly Dictionary<string, Animation> art = new();
		readonly Dictionary<string, uint> lastSelected = new();
		readonly Dictionary<string, List<Member>> groups = new();
		string[] order = Array.Empty<string>();
		IReadOnlyList<Rectangle> cells = Array.Empty<Rectangle>();
		Size artSize = new(60,48);
		long nextRefresh;
		string pressed;
		Rectangle pressedBounds;
		public int HeaderCount => order.Length;
		public IReadOnlyList<string> VisibleIdentities => order;
		public IReadOnlyList<Rectangle> HeaderCells => cells;
		[ObjectCreator.UseCtor]
		public HeroPortraitsWidget(World world, WorldRenderer worldRenderer)
		{
			this.world = world; renderer = worldRenderer;
		}
		public override void Tick()
		{
			if (Game.RunTime >= nextRefresh) { RefreshRoster(); nextRefresh = Game.RunTime + 100; }
		}
		public void RefreshRoster()
		{
			groups.Clear();
			if (world.LocalPlayer == null || world.LocalPlayer.Spectating || world.LocalPlayer.WinState == WinState.Lost)
			{ order = Array.Empty<string>(); return; }
			var visited = new HashSet<Actor>();
			void Visit(Actor actor, Actor target, int depth)
			{
				if (actor.IsDead || actor.Owner != world.LocalPlayer || !visited.Add(actor)) return;
				var id = HeroPortraitCatalog.Identity(actor.Info.Name);
				if (id == null)
				{
					var image = actor.Info.TraitInfoOrDefault<RenderSpritesInfo>();
					id = HeroPortraitCatalog.Identity(image?.GetImage(actor.Info, actor.Owner.Faction.InternalName));
				}
				if (id != null && target.IsInWorld && !target.IsDead && target.Info.HasTraitInfo<ISelectableInfo>())
				{
					if (!groups.TryGetValue(id,out var members)) groups[id] = members = new List<Member>();
					members.Add(new Member(actor,target));
				}
				if (depth < 4 && actor.TraitOrDefault<Cargo>() is Cargo cargo)
					foreach(var passenger in cargo.Passengers) Visit(passenger,target,depth+1);
			}
			foreach(var actor in world.Actors.Where(a=>a.IsInWorld && a.Owner==world.LocalPlayer)) Visit(actor,actor,0);
			foreach(var members in groups.Values) members.Sort((a,b)=>a.Hero.ActorID.CompareTo(b.Hero.ActorID));
			order = HeroPortraitCatalog.Identities.Where(groups.ContainsKey).ToArray();
		}
		public void SetHeaderCells(IReadOnlyList<Rectangle> layout, Size size) { cells=layout??Array.Empty<Rectangle>();artSize=size; }
		public bool SelectHero(string id)
		{
			RefreshRoster();
			if (world.IsGameOver) return false;
			if (!groups.TryGetValue(id,out var members)) return false;
			lastSelected.TryGetValue(id,out var last);
			var member = members.FirstOrDefault(m=>m.Hero.ActorID>last) ?? members[0];
			if (!member.Target.IsInWorld || member.Target.IsDead || member.Target.Owner!=world.LocalPlayer) return false;
			lastSelected[id]=member.Hero.ActorID;
			world.CancelInputMode();
			world.Selection.Combine(world,new[]{member.Target},false,true);
			renderer.Viewport.Center(member.Target.CenterPosition);
			return true;
		}
		public override Rectangle EventBounds => cells.Count==order.Length && cells.Count>0 ? cells.Union() : Rectangle.Empty;
		public override bool EventBoundsContains(int2 location) => cells.Count==order.Length && IosSupportPowerCellPolicy.Contains(cells,location);
		public override bool HandleMouseInput(MouseInput input)
		{
			if(input.Event==MouseInputEvent.Down && input.Button==MouseButton.Left && EventBoundsContains(input.Location))
			{
				if(!TakeMouseFocus(input)) return false;
				var slot=Enumerable.Range(0,cells.Count).First(i=>cells[i].Contains(input.Location));
				pressed=order[slot];pressedBounds=cells[slot];return true;
			}
			if(!HasMouseFocus) return false;
			if(input.Event==MouseInputEvent.Up || input.Event==MouseInputEvent.Cancel)
			{
				if(input.Event==MouseInputEvent.Up && pressed!=null && pressedBounds.Contains(input.Location)) SelectHero(pressed);
				pressed=null;YieldMouseFocus(input);return true;
			}
			return true;
		}
		public override void Draw()
		{
			if(cells.Count!=order.Length) return;
			for(var i=0;i<order.Length;i++)
			{
				var id=order[i];
				if(!groups[id].Any(m=>!m.Hero.IsDead && m.Hero.Owner==world.LocalPlayer)) continue;
				if(!art.TryGetValue(id,out var animation))
				{ animation=new Animation(world,"hero-portrait-"+id);animation.Play("icon");art[id]=animation; }
				var rect=IosSupportPowerCellPolicy.CenterArt(cells[i],artSize);
				var sprite=animation.Image;
				WidgetUtils.DrawPanel("settings-v2-control",rect);
				var inset=new Rectangle(rect.X+2,rect.Y+2,Math.Max(1,rect.Width-4),Math.Max(1,rect.Height-4));
				WidgetUtils.DrawSpriteCentered(sprite,renderer.Palette("chrome"),new float2(inset.X+inset.Width/2f,inset.Y+inset.Height/2f),ProductionIconPresentation.Scale(new Size((int)sprite.Size.X,(int)sprite.Size.Y),new Size(inset.Width,inset.Height),true));
				if(!ChromeMetrics.TryGet("FactionSuffix-"+world.LocalPlayer.Faction.InternalName,out string skin)) skin=world.LocalPlayer.Faction.InternalName;
				WidgetUtils.DrawSprite(ChromeProvider.GetImage("sidebar-"+skin,"background-supportoverlay"),new float2(rect.X-1,rect.Y-1),new float2(rect.Width+2,rect.Height+2));
				if(groups[id].Any(m=>world.Selection.Actors.Contains(m.Target)))
					Game.Renderer.RgbaColorRenderer.DrawRect(new float3(rect.X,rect.Y,0),new float3(rect.Right,rect.Bottom,0),2,Color.Gold);
			}
		}
	}
}
