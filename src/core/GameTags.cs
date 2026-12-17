using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Gamesmiths.Forge.Godot.Core;
using Gamesmiths.Forge.Tags;

namespace Slotforge;

/// <summary>
/// Tag access. Every tag the game uses lives in res://forge_tags.tres (a ForgeTagsSource, editable in the plugin's
/// Tags dock) and is resolved through the plugin's ForgeManagers singleton.
/// </summary>
public static class T
{
	private static readonly Dictionary<string, Tag> _tags = [];
	private static readonly Dictionary<string, TagContainer> _singles = [];

	public const string Incapacitated = "state.incapacitated";
	public const string Rooted = "state.rooted";
	public const string Silenced = "state.silenced";
	public const string Feared = "state.feared";
	public const string Charmed = "state.charmed";
	public const string Invisible = "state.invisible";
	public const string BlindedState = "state.blinded";

	public static readonly string[] Reactions =
	[
		"conflagration", "thaw", "vaporize", "toxicblast", "cauterize", "flashfreeze", "quench", "conduct", "shatter",
		"septic", "purge", "eclipse", "flux", "detonation", "thunderclap", "douse", "discharge", "doom", "plagueburst",
		"hexspread", "iceshards",
	];

	private static TagsManager Manager => ForgeManagers.Instance.TagsManager;

	public static Tag Get(string key)
	{
		if (!_tags.TryGetValue(key, out Tag tag))
		{
			tag = Tag.RequestTag(Manager, key);
			_tags[key] = tag;
		}

		return tag;
	}

	public static TagContainer One(string key)
	{
		if (!_singles.TryGetValue(key, out TagContainer? c))
		{
			c = Manager.RequestTagContainer([key]);
			_singles[key] = c;
		}

		return c;
	}

	public static TagContainer Set(params string[] keys) => Manager.RequestTagContainer(keys);

	public static void ResetCache()
	{
		_tags.Clear();
		_singles.Clear();
	}

	public static string Status(string id) => "status." + id;

	public static string Sense(string tagKey) => "event.sense." + tagKey;

	/// <summary>Every tag the content needs. Derived from the libraries so tags can never drift from the data.</summary>
	public static IEnumerable<string> All()
	{
		var tags = new SortedSet<string>(StringComparer.Ordinal)
		{
			Incapacitated, Rooted, Silenced, Feared, Charmed, Invisible, BlindedState,
			"team.player", "team.enemy",
			"trait.undead", "trait.flying", "trait.construct", "trait.boss",
			"setbycaller.amount",
			"event.cast.kind.button", "event.cast.kind.auto", "event.cast.kind.triggered",
			"event.crit", "event.kill", "event.dodge", "event.round.start", "event.round.end", "event.health.low",
			"event.ward.broken", "event.heal", "event.reaction", "event.status.expired",
			"cue.status",
		};

		foreach (Element e in El.All)
		{
			string k = El.Key(e);
			tags.Add("element." + k);
			tags.Add("event.damage.dealt." + k);
			tags.Add("event.damage.taken." + k);
			tags.Add("event.cast.school." + k);
		}

		foreach (string r in Reactions)
		{
			tags.Add("event.reaction." + r);
		}

		foreach (StatusDef s in StatusLibrary.Defs.Values)
		{
			tags.Add(Status(s.Id));
			tags.Add("immune." + s.Id);
			tags.Add("event.status.gained." + s.Id);
			tags.Add("event.status.applied." + s.Id);
			tags.Add("event.status.expired." + s.Id);
			tags.Add("cue.status." + s.Id);
			tags.Add(Sense(Status(s.Id)));

			foreach (string st in s.States)
			{
				tags.Add(st);

				if (st.StartsWith("state.", StringComparison.Ordinal))
				{
					tags.Add(Sense(st));
				}
			}
		}

		foreach (AbilityDef a in AbilityLibrary.Defs.Values)
		{
			tags.Add("ability." + a.Id);
			tags.Add("cooldown." + a.Id);
			tags.Add("event.cast.id." + a.Id);

			foreach (string t in a.Tags)
			{
				tags.Add("event.cast.tag." + t);
			}

			if (a.Trigger.Kind is TriggerKind.OnEvent or TriggerKind.OnCast && a.Trigger.Arg.Length > 0)
			{
				tags.Add(a.Trigger.Arg);
			}
		}

		foreach (GearDef g in GearLibrary.Defs.Values)
		{
			foreach (string t in g.GrantsTags)
			{
				tags.Add(t);
			}
		}

		return tags;
	}

	/// <summary>Serializes the tag list in the plugin's ForgeTagsSource resource format.</summary>
	public static string BuildTagSourceFile(IEnumerable<string> tags)
	{
		var sb = new StringBuilder();
		sb.Append("[gd_resource type=\"Resource\" script_class=\"ForgeTagsSource\" format=3]\n\n");
		sb.Append("[ext_resource type=\"Script\" path=\"res://addons/forge/resources/ForgeTagsSource.cs\" id=\"1_tags\"]\n\n");
		sb.Append("[resource]\nscript = ExtResource(\"1_tags\")\n");
		sb.Append("RegisteredTags = Array[String]([");
		sb.Append(string.Join(", ", tags.Select(t => "\"" + t + "\"")));
		sb.Append("])\n");
		return sb.ToString();
	}
}
