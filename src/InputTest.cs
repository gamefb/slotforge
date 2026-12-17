using System.Collections.Generic;
using Godot;

namespace Slotforge;

/// <summary>
/// "--inputtest": feeds real keyboard and mouse events through Godot's input pipeline (pick a card with 1, walk with
/// D, attack with the left button, dash with Space, open the sheet with Tab) and reports whether the game responded.
/// </summary>
public sealed class InputTest(string shotPath)
{
	private double _t;
	private int _step;
	private Vector2 _start;
	private int _failures;

	private static void SendKey(Key key, bool pressed)
	{
		Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed });
	}

	private static void SendMouse(Vector2 at, bool? left)
	{
		Input.WarpMouse(at);
		Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });

		if (left is { } pressed)
		{
			Input.ParseInputEvent(new InputEventMouseButton
			{
				ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at,
				ButtonMask = pressed ? MouseButtonMask.Left : 0,
			});
		}
	}

	private void Expect(bool ok, string what)
	{
		GD.Print($"[inputtest] {(ok ? "ok  " : "FAIL")} {what}");

		if (!ok)
		{
			_failures++;
		}
	}

	public void Update(double dt)
	{
		World w = World.I;
		_t += dt;
		Vector2 screen = w.GetViewportRect().Size;

		switch (_step)
		{
			case 0 when w.Slots.CanChoose:
				SendKey(Key.Key1, true);
				SendKey(Key.Key1, false);
				_step = 1;
				break;
			case 1 when w.State == Phase.Fighting:
				Expect(w.Player.Loadout.Order.Count == 3, "pressing 1 took the first card (now " + w.Player.Loadout.Order[^1].Def.Name + ")");
				_start = w.Player.WPos;
				SendKey(Key.D, true);
				SendMouse((screen / 2f) + new Vector2(220, -20), true);
				_t = 0;
				_step = 2;
				break;
			case 2 when _t > 1.5:
				Expect(w.Player.WPos.DistanceTo(_start) > 2f, $"holding D walked the player ({_start} -> {w.Player.WPos})");
				Expect(w.RunStats.Casts.GetValueOrDefault("slash") >= 2, "holding the left mouse button slashes");
				Expect(w.Player.AimDir.Dot(Iso.ToWorld(new Vector2(1, 0)).Normalized()) > 0.8f, "aim follows the mouse");
				SendKey(Key.D, false);
				SendMouse((screen / 2f) + new Vector2(220, -20), false);
				SendKey(Key.Space, true);
				_t = 0;
				_step = 3;
				break;
			case 3 when _t > 0.3:
				SendKey(Key.Space, false);
				Expect(w.RunStats.Casts.GetValueOrDefault("dash") == 1, "Space dashes");
				Expect(w.Player.Has("momentum"), "the dash granted Momentum");
				SendKey(Key.Tab, true);
				SendKey(Key.Tab, false);
				_t = 0;
				_step = 4;
				break;
			case 4 when _t > 0.3:
				Expect(w.Hud.ShowSheet, "Tab opens the character sheet");
				w.GetViewport().GetTexture().GetImage().SavePng(shotPath);
				GD.Print($"[inputtest] {_failures} failure(s)");
				w.GetTree().Quit(_failures == 0 ? 0 : 1);
				_step = 5;
				break;
		}
	}
}
