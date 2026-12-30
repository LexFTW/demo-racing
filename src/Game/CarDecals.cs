using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Stickers on the F1 car, projected with <see cref="Decal"/>s so they follow the bodywork: the team logo
/// on the nose, the race number near the nose tip, and invented sponsors (assets/decals, made by
/// tools/make_decals.py) on the sidepods, the front wing, the rear wing and the nose. In a league they are
/// the sponsors the team has signed (<see cref="UseLeague"/>; a free place stays blank); in quick races
/// they are picked from the team's name. Positions are in the F1
/// model's own frame (glTF units: nose at +Z, car's left at +X, Y up).
/// </summary>
public static class CarDecals
{
    private const string Dir = "res://assets/decals/";

    private static readonly string[] Sponsors =
    {
        "voltara", "northwind", "kaizen", "solaris", "axion", "meridian",
        "torque", "helix", "orbita", "quanta", "velo", "apex",
    };

    /// <summary>Team id → place → sponsor id, for the league on show (null: a quick race).</summary>
    private static Dictionary<string, Dictionary<SponsorSlot, string>>? _signed;

    /// <summary>Show the league's signed sponsors (and custom liveries, <see cref="CarLivery.UseLeague"/>) from now on (null or empty: quick-race stickers).</summary>
    public static void UseLeague(IEnumerable<LeagueCarResponse>? cars)
    {
        var list = cars?.ToList();
        CarLivery.UseLeague(list);
        _signed = list is { Count: > 0 }
            ? list.GroupBy(c => c.TeamId).ToDictionary(g => g.Key, g => g.First().Sponsors
                .Where(kv => Enum.TryParse<SponsorSlot>(kv.Key, out _))
                .ToDictionary(kv => Enum.Parse<SponsorSlot>(kv.Key), kv => kv.Value))
            : null;
    }

    // Decal frames: X = text to the right, Y = out of the surface (projects along -Y), Z = down the picture.
    // On top of the nose and front wing: readable from in front of the car (like the real nose numbers).
    private static readonly Basis Top = Basis.Identity;
    private static readonly Basis RightSide = new(new Vector3(0, 0, 1), new Vector3(-1, 0, 0), new Vector3(0, -1, 0));
    private static readonly Basis LeftSide = new(new Vector3(0, 0, -1), new Vector3(1, 0, 0), new Vector3(0, -1, 0));

    public static void Apply(Node3D model, Team team, Driver driver, CarLivery livery, Texture2D? logo, int rearWingTier = 1)
    {
        // Ink that stands out on what is under the sticker.
        Color Ink(float x, float y, float z) => CarLivery.Ink(livery.At(new Vector3(x, y, z)));
        var onWing = CarLivery.Ink(livery.Main);
        var ink = Ink(1.4f, 1.25f, 0.75f);
        uint h = 2166136261u;
        foreach (char c in team.Id) h = (h ^ c) * 16777619u;
        string main = Sponsors[h % (uint)Sponsors.Length];
        string second = Sponsors[(h / 7 + 3) % (uint)Sponsors.Length];
        if (second == main) second = Sponsors[(h + 5) % (uint)Sponsors.Length];
        string wing = Sponsors[(h / 31 + 7) % (uint)Sponsors.Length];
        if (wing == main || wing == second) wing = Sponsors[(h / 31 + 9) % (uint)Sponsors.Length];
        string? nose = null;
        if (_signed != null)
        {
            var mine = _signed.TryGetValue(team.Id, out var m0) ? m0 : new Dictionary<SponsorSlot, string>();
            main = mine.GetValueOrDefault(SponsorSlot.Main, "");
            second = mine.GetValueOrDefault(SponsorSlot.FrontWing, "");
            wing = mine.GetValueOrDefault(SponsorSlot.RearWing, "");
            nose = mine.GetValueOrDefault(SponsorSlot.Nose);
        }

        // Team logo on top of the nose (sized to the logo's shape).
        if (logo != null)
        {
            float aspect = logo.GetWidth() / (float)Math.Max(1, logo.GetHeight());
            float w = Math.Min(0.78f, 0.7f * aspect), l = w / aspect;
            Add(model, logo, Colors.White, Top, new Vector3(0, 2.0f, 4.0f), new Vector3(w * 0.85f, 1.6f, l * 1.15f));
        }
        // Race number just behind the nose tip.
        if (Number(driver) is { } number)
            Add(model, number, Ink(0.3f, 1f, 5.75f), Top, new Vector3(0, 1.6f, 5.75f), new Vector3(0.42f, 1.4f, 0.42f));

        // Main sponsor on both sidepods, second on the front wing, third on the rear wing.
        if (Tex($"sponsor_{main}") is { } m)
        {
            Add(model, m, ink, RightSide, new Vector3(-1.5f, 1.25f, 0.6f), new Vector3(1.7f, 0.9f, 0.42f));
            Add(model, m, ink, LeftSide, new Vector3(1.5f, 1.25f, 0.6f), new Vector3(1.7f, 0.9f, 0.42f));
        }
        // On the main plane of the front wing, clear of the flaps and the endplates.
        if (Tex($"sponsor_{second}") is { } s)
            foreach (int side in new[] { -1, 1 })
                Add(model, s, Colors.White, Top.Rotated(Vector3.Up, side * WingSweep), new Vector3(side * 1.42f, 0.55f, 6.42f), new Vector3(1.25f, 0.5f, 0.31f));
        if (Tex($"sponsor_{wing}") is { } r)
        {
            // Both faces of the rear wing's flap (one read from ahead, the other from behind) and its endplates,
            // which take the livery from the second step of development on (the flap, on the third).
            var flap = rearWingTier >= 3 ? onWing : Colors.White;
            var plate = rearWingTier >= 2 ? onWing : Colors.White;
            float a = Mathf.DegToRad(FlapAngle), sin = Mathf.Sin(a), cos = Mathf.Cos(a);
            var centre = new Vector3(0, 2.4f, -4.64f);
            var ahead = new Basis(Vector3.Right, new Vector3(0, cos, sin), new Vector3(0, -sin, cos));
            var behind = new Basis(Vector3.Left, new Vector3(0, -cos, -sin), new Vector3(0, -sin, cos));
            // (On the flap itself: when the DRS opens it, they go with it.)
            var moving = CarView.MovableFlap(model);
            Add(moving ?? model, r, flap, ahead, centre - (moving?.Position ?? Vector3.Zero), new Vector3(1.6f, 0.3f, 0.4f));
            Add(moving ?? model, r, flap, behind, centre - (moving?.Position ?? Vector3.Zero), new Vector3(1.6f, 0.3f, 0.4f));
            Add(model, r, plate, RightSide, new Vector3(-1f, 1.95f, -4.2f), new Vector3(1.2f, 0.4f, 0.3f));
            Add(model, r, plate, LeftSide, new Vector3(1f, 1.95f, -4.2f), new Vector3(1.2f, 0.4f, 0.3f));
        }
        // Nose sponsor on both sides of the nose cone.
        if (nose != null && Tex($"sponsor_{nose}") is { } n)
        {
            Add(model, n, Ink(0.4f, 1.02f, NoseZ), RightSide, new Vector3(-0.62f, 1.02f, NoseZ), new Vector3(0.9f, 0.7f, 0.24f));
            Add(model, n, Ink(0.4f, 1.02f, NoseZ), LeftSide, new Vector3(0.62f, 1.02f, NoseZ), new Vector3(0.9f, 0.7f, 0.24f));
        }
    }

    /// <summary>The driver's number, white on nothing.</summary>
    public static Texture2D? Number(Driver driver) => Tex($"number_{Math.Clamp(driver.Number, 0, 99)}");

    /// <summary>The team's logo from the art pack (png, webp or svg), if there is one.</summary>
    public static Texture2D? TeamLogo(Team team)
    {
        if (team.AssetId == "") return null;
        foreach (string ext in new[] { ".png", ".webp", ".svg" })
        {
            string path = $"{RaceHud.ArtPack}teams/{team.AssetId}{ext}";
            if (ResourceLoader.Exists(path)) return GD.Load<Texture2D>(path);
        }
        return null;
    }

    private const float NoseZ = 4.9f;
    /// <summary>Slope of the rear wing's flap, in degrees (FLAP in make_car_hd.py).</summary>
    private const float FlapAngle = 38f;
    /// <summary>The front wing sweeps back outboard: its stickers follow it.</summary>
    private const float WingSweep = 0.3f;

    private static Texture2D? Tex(string name)
    {
        string path = Dir + name + ".png";
        return ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
    }

    private static void Add(Node3D model, Texture2D texture, Color tint, Basis frame, Vector3 position, Vector3 size)
    {
        model.AddChild(new Decal
        {
            Name = "Decal",
            Transform = new Transform3D(frame, position),
            Size = size,
            TextureAlbedo = texture,
            Modulate = tint,
            AlbedoMix = 1,
            NormalFade = 0.35f,
            UpperFade = 0.05f,
            LowerFade = 0.05f,
            DistanceFadeEnabled = true,
            DistanceFadeBegin = 28,
            DistanceFadeLength = 8,
        });
    }
}
