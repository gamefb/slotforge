using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Slotforge;

/// <summary>
/// Headless checks run with "--selftest". Builds a sandbox world and exercises every status, reaction, ability and
/// gear piece through the real Forge pipeline, failing on any exception or broken rule.
/// </summary>
public static class SelfTest
{
	private static int _failures;
	private static int _checks;
	private static World _w = null!;

	private static void Check(bool ok, string what)
	{
		_checks++;

		if (!ok)
		{
			_failures++;
			GD.PrintErr("  FAIL: " + what);
		}
	}

	private static void Run(float seconds)
	{
		for (float t = 0f; t < seconds; t += 1f / 30f)
		{
			_w.Step(1f / 30f);
		}
	}

	private static Enemy Dummy(Vector2 offset, string id = "dummy")
	{
		Enemy e = _w.SpawnEnemy(id, _w.Arena.Center + offset);
		_w.Step(0.7f);
		return e;
	}

	private static void ClearEnemies()
	{
		foreach (Actor a in _w.Actors.ToArray())
		{
			if (a is Enemy)
			{
				a.Dead = true;
			}
		}

		_w.Projectiles.Clear();
		_w.Surfaces.Clear();
		_w.Step(0.05f);
	}

	private static void Section(string name, Action body)
	{
		int before = _failures;
		int errorsBefore = World.DeferredErrors;

		try
		{
			body();
		}
		catch (Exception e)
		{
			_failures++;
			GD.PrintErr($"  EXCEPTION in {name}: {e}");
		}

		if (World.DeferredErrors > errorsBefore)
		{
			_failures += World.DeferredErrors - errorsBefore;
		}

		GD.Print($"[selftest] {name}: {(_failures == before ? "ok" : "FAILED")}");
	}

	public static int Run(Main main)
	{
		_w = new World { Name = "SelfTestWorld" };
		main.AddChild(_w);
		_w.Init(1, true);
		_w.Sandbox = true;
		Player p = _w.Player;

		// Freeze enemies in place so tests are not disturbed by AI: tests step the world manually.
		Section("statuses apply and expire", () =>
		{
			foreach (StatusDef d in StatusLibrary.Defs.Values)
			{
				Enemy e = Dummy(new Vector2(3, 0));
				bool applied = Combat.ApplyStatus(p, e, d.Id);
				Check(applied && e.Has(d.Id), $"{d.Id} should apply");
				ClearEnemies();
			}

			Enemy slow = Dummy(new Vector2(3, 0));
			Combat.ApplyStatus(p, slow, "slowed");
			Check(slow.Stat(S.MoveSpeed) == 60, "slowed should set move speed to 60, got " + slow.Stat(S.MoveSpeed));
			Combat.RemoveStatus(slow, "slowed");
			Check(slow.Stat(S.MoveSpeed) == 100, "move speed should recover");
			ClearEnemies();
		});

		Section("status rules inside Forge", () =>
		{
			Enemy e = Dummy(new Vector2(3, 0));
			Combat.ApplyStatus(p, e, "chilled", 4);
			Check(e.Has("frozen") && !e.Has("chilled"), "4 Chilled should roll into Frozen and clear Chilled");
			Check(e.HasTag(T.Incapacitated), "Frozen should incapacitate");
			Run(3.3f);
			Check(!e.Has("frozen") && e.Has("wet"), "Frozen should thaw into Wet");
			Check(e.Has("steadfast"), "sitting out a freeze should leave the target Steadfast");
			Check(!Combat.ApplyStatus(p, e, "stunned"), "Steadfast should block a follow-up Stun");
			Run(2.6f);
			Check(!e.Has("steadfast"), "Steadfast should wear off");
			Combat.ApplyStatus(p, e, "wet");
			Combat.ApplyStatus(p, e, "burning");
			Check(!e.Has("burning") && !e.Has("wet"), "Burning a Wet target should douse instead");
			Combat.ApplyStatus(p, e, "burning", 2);
			Check(e.Stacks("burning") == 2, "Burning should stack to 2, got " + e.Stacks("burning"));
			int hp = e.Stat(S.Health);
			Run(1.1f);
			Check(e.Stat(S.Health) < hp, "Burning should deal damage over time");
			Combat.ApplyStatus(p, e, "wet");
			Check(!e.Has("burning"), "Wet should put out Burning");
			Combat.RemoveStatus(e, "wet");
			Combat.ApplyStatus(p, e, "shocked", 3);
			Check(e.Has("stunned"), "3 Shocked should Stun");
			ClearEnemies();

			Combat.ApplyStatus(p, p, "hasted");
			Check(p.Stat(S.MoveSpeed) == 130, "Hasted should give 130 move speed, got " + p.Stat(S.MoveSpeed));
			Run(5.3f);
			Check(!p.Has("hasted") && p.Has("lethargic"), "Haste should end in Lethargy");
			Run(3f);

			Enemy imp = Dummy(new Vector2(3, 0), "imp");
			Check(!Combat.ApplyStatus(p, imp, "burning"), "Cinder Imps are immune to Burning");
			ClearEnemies();
		});

		Section("reactions", () =>
		{
			void Expect(string reaction, Action<Enemy, Enemy> setup)
			{
				Enemy a = Dummy(new Vector2(3, 0));
				Enemy b = Dummy(new Vector2(3.8f, 0.5f));
				int before = _w.RunStats.Reactions.GetValueOrDefault(reaction);
				setup(a, b);
				_w.Drain();
				Run(0.2f);
				Check(_w.RunStats.Reactions.GetValueOrDefault(reaction) > before, $"reaction '{reaction}' should fire");
				ClearEnemies();
			}

			Expect("conduct", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "wet");
				Combat.ApplyStatus(p, b, "wet");
				Combat.Damage(p, a, 10, Element.Lightning);
				_w.Drain();
				Check(a.Has("electrified"), "Conduct should Electrify the target");
				Check(b.Has("electrified"), "Conduct should jump to the other Wet enemy");
			});
			Expect("flashfreeze", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "wet");
				Combat.Damage(p, a, 5, Element.Cold);
				_w.Drain();
				Check(a.Has("frozen"), "Cold on Wet should Freeze");
			});
			Expect("shatter", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "chilled", 4);
				int hp = a.Stat(S.Health);
				Combat.Damage(p, a, 20, Element.Physical, Dmg.NoCrit);
				_w.Drain();
				Check(!a.Has("frozen"), "Shatter should consume Frozen");
				Check(hp - a.Stat(S.Health) >= 20, "Shatter should double the hit");
				Check(b.Has("chilled"), "Shatter shards should Chill neighbours");
			});
			Expect("conflagration", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "oiled");
				Combat.Damage(p, a, 10, Element.Fire);
				_w.Drain();
				Check(a.Has("burning") && b.Has("burning"), "Conflagration should Burn everything nearby");
				Check(!a.Has("oiled"), "Conflagration should consume Oiled");
			});
			Expect("toxicblast", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "poisoned", 4);
				Combat.Damage(p, a, 5, Element.Fire);
			});
			Expect("thaw", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "chilled", 4);
				Combat.Damage(p, a, 5, Element.Fire);
				_w.Drain();
				Check(a.Has("wet") && !a.Has("frozen"), "Fire should thaw Frozen into Wet");
			});
			Expect("vaporize", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "wet");
				Combat.Damage(p, a, 5, Element.Fire);
			});
			Expect("quench", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "burning");
				Combat.Damage(p, a, 5, Element.Cold);
			});
			Expect("septic", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "bleeding", 3);
				Combat.Damage(p, a, 5, Element.Poison);
				_w.Drain();
				Check(a.Stacks("poisoned") >= 6 && !a.Has("bleeding"), "Septic should convert Bleeding into Poison");
			});
			Expect("cauterize", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "bleeding", 3);
				Combat.Damage(p, a, 5, Element.Fire);
			});
			Expect("purge", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "hexed");
				Combat.Damage(p, a, 10, Element.Radiant);
			});
			Expect("eclipse", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "dazzled", 4);
				Combat.Damage(p, a, 5, Element.Shadow);
				_w.Drain();
				Check(a.Has("blinded"), "Eclipse should Blind");
			});
			Expect("flux", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "poisoned");
				Combat.Damage(p, a, 5, Element.Arcane);
				_w.Drain();
				Check(a.Has("unstable"), "Flux should add Unstable");
			});
			Expect("detonation", (a, b) => Combat.ApplyStatus(p, a, "unstable", 5));
			Expect("thunderclap", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "resonance", 5);
				_w.Drain();
				Check(a.Has("prone"), "Thunderclap should knock Prone");
			});
			Expect("doom", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "doomed");
				Run(4.3f);
			});
			Expect("discharge", (a, b) =>
			{
				Combat.ApplyStatus(p, p, "charge", 5);
				Combat.Damage(p, a, 5, Element.Physical);
				_w.Drain();
				Check(!p.Has("charge"), "Discharge should spend Static Charge");
			});
			Expect("douse", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "wet");
				Combat.ApplyStatus(p, a, "burning");
			});
			Expect("hexspread", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "hexed");
				Combat.Kill(a, p);
				_w.Drain();
				Check(b.Has("hexed"), "Hex should spread on death");
			});
			Expect("iceshards", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "chilled", 4);
				Combat.Kill(a, p);
			});
			Expect("plagueburst", (a, b) =>
			{
				Combat.ApplyStatus(p, a, "poisoned", 6);
				Combat.Kill(a, p);
				_w.Drain();
				Check(_w.Surfaces.At(a.WPos) == SurfaceType.Poison, "Plague Burst should leave a poison cloud");
			});

			Combat.RemoveStatus(p, "blessed");
		});

		Section("surfaces", () =>
		{
			Vector2 at = _w.Arena.Center + new Vector2(-5, 0);
			_w.Surfaces.Paint(at, 1.2f, SurfaceType.Oil, 10f, p);
			Check(_w.Surfaces.At(at) == SurfaceType.Oil, "oil should paint");
			_w.Surfaces.Touch(at, 0.4f, Element.Fire, p);
			Run(1.5f);
			Check(_w.Surfaces.At(at + new Vector2(0.9f, 0)) == SurfaceType.Fire, "fire should spread across oil");
			_w.Surfaces.Paint(at, 1.5f, SurfaceType.Water, 10f, p);
			Check(_w.Surfaces.At(at) == SurfaceType.Steam, "water on fire should make steam");
			Run(3.2f);
			_w.Surfaces.Paint(at, 1.5f, SurfaceType.Water, 10f, p);
			_w.Surfaces.Touch(at, 1.5f, Element.Cold, p);
			Check(_w.Surfaces.At(at) == SurfaceType.Ice, "cold should freeze water");
			_w.Surfaces.Paint(at, 1.5f, SurfaceType.Fire, 3f, p);
			Check(_w.Surfaces.At(at) == SurfaceType.Water, "fire should melt ice");
			_w.Surfaces.Touch(at, 1.5f, Element.Lightning, p);
			Check(_w.Surfaces.At(at) == SurfaceType.Electrified, "lightning should electrify water");
			Enemy e = Dummy(at - _w.Arena.Center);
			Run(0.6f);
			Check(e.Has("electrified") || e.Has("wet"), "standing in electrified water should hurt");
			ClearEnemies();
			Run(4f);
		});

		Section("every enemy fights", () =>
		{
			p.BotControlled = true;
			p.BotMove = Vector2.Zero;

			foreach (EnemyDef d in EnemyLibrary.Defs.Values.Where(d => d.Id != "dummy"))
			{
				int errors = World.DeferredErrors;
				Combat.Adjust(p, S.Health, 9999);
				Combat.Adjust(p, S.Ward, 9999);
				Enemy e = Dummy(new Vector2(2.5f, 0), d.Id);
				long taken = _w.RunStats.DamageTaken;
				Run(d.Id == "croupier" ? 12f : 6f);
				Check(_w.RunStats.DamageTaken > taken || d.Id == "beetle", d.Id + " should manage to hurt the player");
				Check(World.DeferredErrors == errors, d.Id + " raised an error");
				ClearEnemies();
				Combat.Cleanse(p);
				Run(1.5f);
			}
		});

		Section("every player ability", () =>
		{
			foreach (AbilityDef def in AbilityLibrary.Defs.Values.Where(a => a.Pool is "player" or "innate").ToArray())
			{
				int errors = World.DeferredErrors;
				Combat.Adjust(p, S.Energy, 999);
				Combat.Adjust(p, S.Health, 999);
				Enemy a = Dummy(new Vector2(2, 0));
				Enemy b = Dummy(new Vector2(2.6f, 0.8f));
				p.BotAim = a.WPos;
				p.BotControlled = true;
				OwnedAbility owned = p.Loadout.Add(def, 2);
				Check(owned.Level >= 2, def.Id + " should be owned at level 2");
				Check(!p.HasTag(T.Incapacitated) && !p.HasTag(T.Silenced), "player should be free to act before testing " + def.Id);

				switch (def.Trigger.Kind)
				{
					case TriggerKind.Button:
					case TriggerKind.Auto:
						bool ok = owned.Handle!.TryActivate(out var failure);
						Check(ok, $"{def.Id} should activate ({failure})");
						break;
					case TriggerKind.OnStatusGain:
					case TriggerKind.WhileStatus:
						Combat.ApplyStatus(a, p, def.Trigger.Arg);
						break;
					case TriggerKind.NearbyEnemyStatus:
						if (def.Trigger.Arg.StartsWith("status.", StringComparison.Ordinal))
						{
							Combat.ApplyStatus(p, a, def.Trigger.Arg[7..], def.Trigger.Arg == "status.frozen" ? 1 : 2);
						}
						else
						{
							Combat.ApplyStatus(p, a, "stunned");
						}

						// Other abilities owned by now may consume the status first (Radiant purges Hexed, say), so
						// also hand the ability its event directly. The world's own polling is covered by the rest.
						Combat.Raise(p, def.Trigger.TagKey!, a);
						break;
					case TriggerKind.OnCast:
					case TriggerKind.OnEvent:
						Combat.Raise(p, def.Trigger.Arg, a, 5f);
						break;
				}

				Run(1.2f);

				if (def.Trigger.Kind != TriggerKind.Passive && def.Condition is null && def.Trigger.Kind != TriggerKind.WhileStatus)
				{
					Check(_w.RunStats.Casts.GetValueOrDefault(def.Id) > 0, def.Id + " never ran its script");
				}

				Check(World.DeferredErrors == errors, def.Id + " raised an error");
				ClearEnemies();
				Combat.Cleanse(p);
				Run(0.2f);
			}
		});

		Section("every gear piece", () =>
		{
			foreach (GearDef g in GearLibrary.Defs.Values)
			{
				int errors = World.DeferredErrors;
				Enemy a = Dummy(new Vector2(2, 0));
				p.Loadout.Equip(g);
				Check(p.Loadout.HasGear(g.Id), g.Id + " should equip");

				foreach (AbilityDef def in g.GrantedDefs)
				{
					switch (def.Trigger.Kind)
					{
						case TriggerKind.OnStatusGain:
						case TriggerKind.WhileStatus:
							Combat.ApplyStatus(a, p, def.Trigger.Arg);
							break;
						case TriggerKind.NearbyEnemyStatus:
							Combat.ApplyStatus(p, a, def.Trigger.Arg[7..]);
							break;
						case TriggerKind.OnCast:
						case TriggerKind.OnEvent:
							Combat.Raise(p, def.Trigger.Arg, a, 5f);
							break;
					}
				}

				Run(1.2f);
				Check(World.DeferredErrors == errors, g.Id + " raised an error");
				ClearEnemies();
				Combat.Cleanse(p);
			}

			Check(p.Loadout.Gear.Count == 8 && p.Loadout.SecondRing is not null, "all gear slots should be filled");
		});

		GD.Print($"[selftest] {_checks} checks, {_failures} failure(s)");
		return _failures;
	}
}
