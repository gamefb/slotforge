using System;
using Godot;

namespace Slotforge;

public partial class Player : Actor
{
	private static readonly Key[] _slotKeys = [Key.None, Key.None, Key.Q, Key.E, Key.R, Key.F, Key.Space];

	public Loadout Loadout = null!;
	public Vector2 AimDir = Vector2.Right;
	public Vector2 AimPoint;
	public Vector2 MoveDir;
	public (AbilityDef Def, int Level)? LastButtonCast;
	public bool LastButtonWasSpell;

	// When a bot (the demo driver) is in control it writes these instead of the keyboard and mouse.
	public bool BotControlled;
	public Vector2 BotMove;
	public Vector2 BotAim;
	public readonly bool[] BotPress = new bool[Loadout.ButtonSlots];

	protected override float BodyHeight => 42f;

	public void Setup(Vector2 at)
	{
		WPos = at;
		Team = 0;
		DisplayName = "The Gambler";
		InitForge(180, 100, 10, ["team.player"]);
		Loadout = new Loadout(this);
		Loadout.Add(AbilityLibrary.Get("slash"));
		Loadout.Add(AbilityLibrary.Get("dash"));
	}

	public void Control(float dt)
	{
		if (Dead)
		{
			return;
		}

		AimPoint = BotControlled ? BotAim : Iso.ToWorld(W.GetGlobalMousePosition());
		Vector2 toAim = AimPoint - WPos;
		AimDir = toAim.LengthSquared() > 0.0001f ? toAim.Normalized() : Facing;

		Vector2 input = BotControlled ? BotMove : ReadMove();
		MoveDir = input;
		bool helpless = HasTag(T.Incapacitated);
		bool dashing = UpdateForcedMotion(dt);

		if (!dashing && !helpless && !HasTag(T.Rooted) && input.LengthSquared() > 0.01f)
		{
			float speed = 4.3f * Stat(S.MoveSpeed) / 100f;
			MoveBy(input.Normalized() * speed * dt);
			Facing = input.Normalized();
			Moving = true;
		}
		else
		{
			Moving = dashing;
		}

		for (int slot = 0; slot < Loadout.ButtonSlots; slot++)
		{
			if (Pressed(slot) && Loadout.Buttons[slot] is { } id && Loadout.Abilities.TryGetValue(id, out OwnedAbility? owned))
			{
				if (owned.Handle is not null && owned.Handle.TryActivate(out _) && slot == 0)
				{
					Facing = AimDir;
				}
			}
		}
	}

	private bool Pressed(int slot)
	{
		if (BotControlled)
		{
			return BotPress[slot];
		}

		return slot switch
		{
			0 => Input.IsMouseButtonPressed(MouseButton.Left),
			1 => Input.IsMouseButtonPressed(MouseButton.Right),
			_ => Input.IsKeyPressed(_slotKeys[slot]),
		};
	}

	/// <summary>WASD moves along the screen axes, which are the diagonals of the world grid.</summary>
	private static Vector2 ReadMove()
	{
		var screen = Vector2.Zero;

		if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up))
		{
			screen.Y -= 1f;
		}

		if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down))
		{
			screen.Y += 1f;
		}

		if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left))
		{
			screen.X -= 1f;
		}

		if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right))
		{
			screen.X += 1f;
		}

		if (screen == Vector2.Zero)
		{
			return Vector2.Zero;
		}

		return Iso.ToWorld(new Vector2(screen.X, screen.Y * 0.5f)).Normalized();
	}

	public override void NoteProc(AbilityDef def)
	{
		OwnedAbility? owned = Loadout.Find(def);

		if (owned is not null)
		{
			owned.ProcFlash = 0.6f;
		}

		W.RunStats.NoteCast(def);
	}

	public override void OnDeath(Actor? killer)
	{
		W.Fx.Callout(WPos, "DEFEATED", new Color("ff5a5a"));
	}

	protected override void DrawBody()
	{
		float bob = Moving ? MathF.Sin(Anim * 14f) * 1.5f : MathF.Sin(Anim * 2.5f) * 0.8f;
		float dir = Iso.ToScreen(Facing).X >= 0 ? 1f : -1f;
		Color cloak = Tint(new Color("2f7f8f"));
		Color trim = Tint(new Color("ffd24a"));
		Color skin = Tint(new Color("f0c8a0"));

		// Cloak.
		DrawColoredPolygon([new Vector2(-11, 0), new Vector2(11, 0), new Vector2(7, -27 + bob), new Vector2(-7, -27 + bob)], cloak);
		DrawColoredPolygon([new Vector2(-11, 0), new Vector2(-4, 0), new Vector2(-6, -26 + bob)], cloak.Darkened(0.25f));
		DrawLine(new Vector2(-7, -9), new Vector2(7, -9), trim, 2f);

		// Head and hat (a gambler's flat-brim).
		DrawCircle(new Vector2(0, -33 + bob), 6.5f, skin);
		DrawRect(new Rect2(-9, -40 + bob, 18, 3), Tint(new Color("1c1c26")));
		DrawRect(new Rect2(-5.5f, -46 + bob, 11, 7), Tint(new Color("1c1c26")));
		DrawRect(new Rect2(-5.5f, -41.5f + bob, 11, 1.5f), trim);

		// Blade, tinted by any weapon coating.
		Color blade = new("e8e8f0");

		if (Has("coat_fire"))
		{
			blade = El.Col(Element.Fire);
		}
		else if (Has("coat_cold"))
		{
			blade = El.Col(Element.Cold);
		}
		else if (Has("coat_poison"))
		{
			blade = El.Col(Element.Poison);
		}
		else if (Has("coat_lightning"))
		{
			blade = El.Col(Element.Lightning);
		}

		DrawLine(new Vector2(9 * dir, -16 + bob), new Vector2(22 * dir, -30 + bob), Tint(blade), 3f);
		DrawLine(new Vector2(7 * dir, -19 + bob), new Vector2(12 * dir, -13 + bob), trim, 2.5f);

		int charge = Stacks("charge");

		for (int i = 0; i < charge; i++)
		{
			float a = (Anim * 3f) + (i * Mathf.Tau / 5f);
			DrawCircle(new Vector2(MathF.Cos(a) * 16f, -20f + (MathF.Sin(a) * 7f)), 2.2f, El.Col(Element.Lightning));
		}
	}
}
