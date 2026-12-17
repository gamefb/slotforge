using System;
using System.Linq;
using Godot;

namespace Slotforge;

/// <summary>
/// Entry point. Flags after "--" on the command line:
///   --gen-tags   rewrite forge_tags.tres from the content tables and quit
///   --selftest   headless: exercise every status, ability, gear piece and reaction, then quit
///   --demo       let a bot play and save screenshots to user://shots
///   --inputtest  drive the game with synthetic keyboard and mouse events and check it responds
///   --seed=N     fix the random seed
/// </summary>
public partial class Main : Node2D
{
	private World? _world;
	private int _seed = 7;

	public static Main? Instance { get; private set; }

	public DemoBot? Bot { get; private set; }

	private InputTest? _inputTest;

	public override void _Process(double delta) => _inputTest?.Update(delta);

	public override void _Ready()
	{
		Instance = this;
		string[] args = OS.GetCmdlineUserArgs();

		foreach (string a in args)
		{
			if (a.StartsWith("--seed=", StringComparison.Ordinal) && int.TryParse(a[7..], out int seed))
			{
				_seed = seed;
			}
		}

		if (args.Contains("--gen-tags"))
		{
			Content.Define();
			bool ok = Content.WriteTagFile();
			GD.Print(ok ? $"[tags] wrote {T.All().Count()} tags to {Content.TagFile}" : "[tags] could not write the tag file");
			GetTree().Quit(ok ? 0 : 1);
			return;
		}

		Content.Init();

		if (args.Contains("--selftest"))
		{
			int failures = SelfTest.Run(this);
			GetTree().Quit(failures == 0 ? 0 : 1);
			return;
		}

		StartGame();

		if (args.Contains("--demo"))
		{
			Bot = new DemoBot(args);
		}
		else if (args.Contains("--inputtest"))
		{
			_inputTest = new InputTest(ProjectSettings.GlobalizePath("user://inputtest.png"));
		}
	}

	private void StartGame()
	{
		_world = new World { Name = "World" };
		AddChild(_world);
		_world.Init(_seed, false);

		// The run opens with a free spin: your first ability.
		_world.State = Phase.Reward;
		_world.Slots.Open(0);
	}

	public void Restart()
	{
		if (_world is not null)
		{
			RemoveChild(_world);
			_world.QueueFree();
		}

		_seed++;
		StartGame();
	}
}
