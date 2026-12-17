using System;
using System.Collections.Generic;
using System.Linq;
using Gamesmiths.Forge.Godot.Core;
using Gamesmiths.Forge.Godot.Resources;
using Godot;

namespace Slotforge;

/// <summary>Builds every status, ability and gear definition into Forge data, once per run.</summary>
public static class Content
{
	public const string TagFile = "res://forge_tags.tres";

	private static bool _built;

	public static void Define()
	{
		StatusLibrary.Define();
		AbilityLibrary.Define();
	}

	public static void Init()
	{
		if (_built)
		{
			return;
		}

		Define();
		EnsureTags();
		StatusLibrary.Build();
		Combat.Build();
		AbilityLibrary.Build();
		GearLibrary.Build();
		_built = true;

		int abilities = AbilityLibrary.Defs.Values.Count(a => a.Pool == "player");
		GD.Print($"[content] {StatusLibrary.Defs.Count} statuses, {abilities} abilities, {GearLibrary.Defs.Count} gear, " +
			$"{AbilityLibrary.Defs.Values.Count(a => a.Pool == "gear")} gear abilities, {EnemyLibrary.Defs.Count} enemies, " +
			$"{T.Reactions.Length} reactions, {T.All().Count()} tags");
	}

	/// <summary>
	/// The plugin loads tags from forge_tags.tres at boot. If content was added since that file was written, top the
	/// registry up in memory (and rewrite the file when running from source) so a stale file can never break a run.
	/// </summary>
	private static void EnsureTags()
	{
		string[] need = [.. T.All()];
		var have = new HashSet<string>(ForgeTagsSource.LoadRegisteredTags(), StringComparer.OrdinalIgnoreCase);
		string[] missing = [.. need.Where(t => !have.Contains(t))];

		if (missing.Length == 0)
		{
			return;
		}

		GD.Print($"[tags] {missing.Length} tag(s) missing from {TagFile}; refreshing the registry.");
		WriteTagFile();
		_ = new ForgeManagers([.. need.Union(have)]);
		T.ResetCache();
	}

	public static bool WriteTagFile()
	{
		using FileAccess? file = FileAccess.Open(TagFile, FileAccess.ModeFlags.Write);

		if (file is null)
		{
			return false;
		}

		file.StoreString(T.BuildTagSourceFile(T.All()));
		return true;
	}
}
