using System;
using DemoRacing.Domain;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Stickers on the F1 car, projected with <see cref="Decal"/>s so they follow the bodywork: the team logo
/// on the nose, the race number near the nose tip, and invented sponsors (assets/decals, made by
/// tools/make_decals.py) on the sidepods, the front wing and the rear wing. Positions are in the F1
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

    // Decal frames: X = text to the right, Y = out of the surface (projects along -Y), Z = down the picture.
    // On top of the nose and front wing: readable from in front of the car (like the real nose numbers).
    private static readonly Basis Top = Basis.Identity;
    // On top of the rear wing: readable from behind.
    private static readonly Basis TopRear = new(new Vector3(-1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, -1));
    private static readonly Basis RightSide = new(new Vector3(0, 0, 1), new Vector3(-1, 0, 0), new Vector3(0, -1, 0));
    private static readonly Basis LeftSide = new(new Vector3(0, 0, -1), new Vector3(1, 0, 0), new Vector3(0, -1, 0));

    public static void Apply(Node3D model, Team team, Driver driver, CarLivery livery, Texture2D? logo)
    {
        // Sponsor colour that stands out on the livery's main colour.
        var ink = livery.Main.Luminance > 0.55f ? new Color("#16161c") : new Color("#f4f4f4");
        uint h = 2166136261u;
        foreach (char c in team.Id) h = (h ^ c) * 16777619u;
        string main = Sponsors[h % (uint)Sponsors.Length];
        string second = Sponsors[(h / 7 + 3) % (uint)Sponsors.Length];
        if (second == main) second = Sponsors[(h + 5) % (uint)Sponsors.Length];
        string wing = Sponsors[(h / 31 + 7) % (uint)Sponsors.Length];
        if (wing == main || wing == second) wing = Sponsors[(h / 31 + 9) % (uint)Sponsors.Length];

        // Team logo on top of the nose (sized to the logo's shape).
        if (logo != null)
        {
            float aspect = logo.GetWidth() / (float)Math.Max(1, logo.GetHeight());
            float w = Math.Min(0.78f, 0.7f * aspect), l = w / aspect;
            Add(model, logo, Colors.White, Top, new Vector3(0, 2.2f, 4.35f), new Vector3(w, 1.6f, l));
        }
        // Race number just behind the nose tip.
        if (Tex($"number_{Math.Clamp(driver.Number, 0, 99)}") is { } number)
            Add(model, number, ink, Top, new Vector3(0, 1.6f, 5.75f), new Vector3(0.42f, 1.4f, 0.42f));

        // Main sponsor on both sidepods, second on the front wing, third on the rear wing.
        if (Tex($"sponsor_{main}") is { } m)
        {
            Add(model, m, ink, RightSide, new Vector3(-1.5f, 1.42f, 0.45f), new Vector3(1.75f, 0.9f, 0.44f));
            Add(model, m, ink, LeftSide, new Vector3(1.5f, 1.42f, 0.45f), new Vector3(1.75f, 0.9f, 0.44f));
        }
        if (Tex($"sponsor_{second}") is { } s)
        {
            Add(model, s, Colors.White, Top, new Vector3(-1.62f, 1.25f, 6.35f), new Vector3(1.35f, 1.9f, 0.36f));
            Add(model, s, Colors.White, Top, new Vector3(1.62f, 1.25f, 6.35f), new Vector3(1.35f, 1.9f, 0.36f));
        }
        if (Tex($"sponsor_{wing}") is { } r)
            Add(model, r, Colors.White, TopRear, new Vector3(0, 2.6f, -4.62f), new Vector3(1.6f, 1.2f, 0.4f));
    }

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
