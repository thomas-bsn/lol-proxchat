using LoLProximityChat.Core.Services;

namespace LoLProximityChat.Tests.Cv;

// Scenes from #39 played frame by frame through MinimapDetector, in the spirit of LoLProxChat's
// tests/cv/tracking-simulation.test.ts (commit f78993a). Time is simulated: one frame every 220 ms like TrackerLoop.
public class TrackingSimulationTests
{
    private const double FrameMs = 220;
    private readonly MinimapDetector _d = new();
    private double _now = 1000;

    private (float x, float y)? Play(MinimapScene s, Func<IReadOnlyList<MinimapDetector.Blob>, float[]>? classify = null)
    {
        _now += FrameMs;
        return _d.Process(s.Rgba, MinimapScene.Size, MinimapScene.Size, _now, classify);
    }

    private (float x, float y)? PlayFor(double seconds, Func<int, MinimapScene> scene, Func<IReadOnlyList<MinimapDetector.Blob>, float[]>? classify = null)
    {
        (float x, float y)? last = null;
        int n = (int)Math.Ceiling(seconds * 1000 / FrameMs);
        for (int i = 0; i < n; i++) last = Play(scene(i), classify);
        return last;
    }

    private static void Near((float x, float y)? game, double px, double py, double tolPx = 3)
    {
        Assert.True(game.HasValue, "no position");
        var (x, y) = MinimapScene.ToPixel(game!.Value);
        Assert.True(Math.Abs(x - px) <= tolPx && Math.Abs(y - py) <= tolPx, $"at ({x:F0},{y:F0}), expected ({px},{py})");
    }

    [Fact]
    public void Locks_on_the_icon_with_the_movement_trail_not_on_a_nearer_ally()
    {
        var pos = PlayFor(2, _ => new MinimapScene().Ally(60, 60).Self(150, 150, trail: (1, 0)));

        Assert.Equal(TrackingState.Locked, _d.State);
        Near(pos, 150, 150);
        Assert.True(_d.Seen);
    }

    [Fact]
    public void An_icon_the_skin_match_calls_a_teammates_is_never_locked_on()
    {
        // Without the hook the scan takes the first ally (raster order, see below)
        _d.IsTeammate = (x, y, _, _) => Math.Abs(x - 60) < 5 && Math.Abs(y - 60) < 5;
        Near(PlayFor(2, _ => new MinimapScene().Ally(60, 60).Ally(180, 160)), 180, 160);
    }

    // ── the camera rectangle picks ours (#39: which icon is ours) ──
    [Fact]
    public void The_camera_rectangle_moves_a_lock_from_a_teammate_to_the_icon_it_keeps_on_screen()
    {
        // No trail, no classifier: the scan can only guess, and takes the teammate first (raster order)
        MinimapScene Scene(int _) => new MinimapScene().Ally(60, 60).Ally(180, 160).Camera(140, 130, 80, 60);
        Near(PlayFor(2, Scene), 60, 60);

        var pos = PlayFor(20, Scene); // 15 s switch cooldown, 10 s of readable camera
        Near(pos, 180, 160);
    }

    [Fact]
    public void After_losing_us_the_rescan_takes_our_icon_back_not_the_teammate()
    {
        MinimapScene Scene(int _) => new MinimapScene().Ally(60, 60).Self(180, 160).Camera(140, 130, 80, 60);
        Near(PlayFor(20, Scene), 180, 160);
        PlayFor(6, _ => new MinimapScene().Ally(60, 60).Camera(140, 130, 80, 60)); // ours hidden 6 s
        Assert.Equal(TrackingState.Scanning, _d.State);
        Assert.False(_d.Seen);

        Near(PlayFor(2, Scene), 180, 160);
    }

    // ── two allies glued together (#39: volume stuck at 39 % / 57 % side by side) ──
    private const int PairGap = 18; // his OFFSET: the two rings merge into one blob too wide for an icon

    private (double x, double y) LockThenJoin()
    {
        for (int i = 0; i < 10; i++) Play(new MinimapScene().Self(80 + i, 150, trail: (-1, 0)));
        // the teammate walks in from 50 px away and settles beside us
        for (int i = 0; i < 8; i++)
        {
            double x = 90 + i;
            Play(new MinimapScene().Self(x, 150).Ally(x + Math.Max(PairGap, 50 - 4 * i), 150));
        }
        return (98, 150);
    }

    [Fact]
    public void The_pair_really_merges_into_a_blob_the_icon_filter_rejects()
    {
        var s = new MinimapScene().Self(100, 150).Ally(100 + PairGap, 150);
        Assert.DoesNotContain(MinimapDetector.FindIcons(s.Rgba, MinimapScene.Size, MinimapScene.Size, MinimapScene.IconDiam), b => b.Teal);
    }

    [Fact]
    public void Walking_glued_to_a_teammate_stays_on_our_side_without_losing_us()
    {
        var (x0, y) = LockThenJoin();
        for (int i = 0; i < 40; i++) // 9 s: past the 5 s that used to force a rescan
        {
            double x = x0 + i;
            var pos = Play(new MinimapScene().Self(x, y).Ally(x + PairGap, y));
            Assert.True(_d.Seen, $"frame {i}: not seen");
            Assert.Equal(TrackingState.Locked, _d.State);
            var (px, _) = MinimapScene.ToPixel(pos!.Value);
            Assert.True(Math.Abs(px - x) <= 8 && Math.Abs(px - x) < Math.Abs(px - (x + PairGap)), $"frame {i}: at {px:F0}, self {x}");
        }
    }

    [Fact]
    public void When_the_pair_splits_the_lock_goes_with_the_player()
    {
        var (x0, y) = LockThenJoin();
        for (int i = 0; i < 12; i++) Play(new MinimapScene().Self(x0 + i, y).Ally(x0 + i + PairGap, y));
        double sx = x0 + 12;
        (float x, float y)? pos = null;
        for (int i = 0; i < 24; i++) pos = Play(new MinimapScene().Self(sx, y - i).Ally(sx + PairGap + i, y + i));
        Near(pos, sx, y - 23);
    }

    [Fact]
    public void Recalling_from_beside_a_teammate_does_not_hand_the_lock_to_them()
    {
        var (x0, y) = LockThenJoin();
        for (int i = 0; i < 12; i++) Play(new MinimapScene().Self(x0 + i, y).Ally(x0 + i + PairGap, y));
        double mate = x0 + 12 + PairGap;
        for (int i = 0; i < 60; i++) // 13 s: ours gone, the teammate stays then walks off
        {
            var pos = Play(new MinimapScene().Ally(mate + i / 2, y));
            if (i >= 10) Assert.False(_d.Seen, $"frame {i}: followed the teammate");
            if (pos is { } p) Assert.True(Math.Abs(MinimapScene.ToPixel(p).x - (mate + i / 2)) > 6 || !_d.Seen);
        }
    }

    // ── recall / teleport to base ──
    [Fact]
    public void A_recall_is_lost_within_a_frame_and_found_again_walking_out_of_the_base()
    {
        Near(PlayFor(2, _ => new MinimapScene().Ally(200, 60).Self(140, 120, trail: (-1, 1))), 140, 120);

        // gone from lane: not seen from the first frame (MinimapTracker stops sending after 2 s)
        Play(new MinimapScene().Ally(200, 60));
        Assert.False(_d.Seen);

        // in the fountain (bottom-left), walking out with its trail: taken however far it is
        (float x, float y)? pos = null;
        for (int i = 0; i < 40; i++) pos = Play(new MinimapScene().Ally(200, 60).Self(20 + i, 255 - i, trail: (-1, 1)));
        Assert.True(_d.Seen);
        Near(pos, 59, 216);
    }

    [Fact]
    public void A_teammate_standing_across_the_map_is_not_taken_after_losing_us()
    {
        PlayFor(2, _ => new MinimapScene().Ally(220, 40).Self(140, 140, trail: (-1, 1)));
        PlayFor(12, _ => new MinimapScene().Ally(220, 40)); // we died
        Assert.False(_d.Seen);
        Assert.Equal(TrackingState.Scanning, _d.State);
    }

    // ── death / disappear ──
    [Fact]
    public void Dying_holds_where_we_were_and_never_jumps_to_an_ally()
    {
        PlayFor(2, _ => new MinimapScene().Ally(200, 200).Self(100, 100, trail: (-1, 0)));
        for (int i = 0; i < 30; i++)
        {
            var pos = Play(new MinimapScene().Ally(200, 200));
            Assert.False(_d.Seen);
            if (pos is { } p) Assert.True(MinimapScene.ToPixel(p).x < 150, "moved onto the ally");
        }
    }

    // Real game (#39, 18/12 capture): a 40 s death timer let the rescan's reach grow over the whole map and lock a
    // teammate, kept for up to a minute after respawn. The Live API says when we are dead.
    [Fact]
    public void While_dead_no_teammate_is_taken_and_the_respawn_finds_us_in_the_fountain()
    {
        PlayFor(2, _ => new MinimapScene().Ally(200, 200).Self(100, 100, trail: (-1, 0)));
        _d.Dead = true;
        for (int i = 0; i < 180; i++) // 40 s
        {
            Play(new MinimapScene().Ally(200 - i / 4, 200));
            Assert.False(_d.Seen, $"frame {i}: took the teammate while dead");
        }
        _d.Dead = false;
        // back in our fountain (bottom-left), no trail yet; the teammate still mid-map
        var pos = PlayFor(2, _ => new MinimapScene().Ally(155, 200).Self(20, 252));
        Assert.True(_d.Seen);
        Near(pos, 20, 252);
    }

    // ── minions and turrets ──
    [Fact]
    public void Never_locks_on_a_minion_wave_or_a_turret()
    {
        PlayFor(3, _ => new MinimapScene().Minions(100, 100).Turret(200, 200));
        Assert.Equal(TrackingState.Scanning, _d.State);
        Assert.Null(_d.Position);
    }

    [Fact]
    public void A_minion_wave_where_the_champion_was_does_not_inherit_the_lock()
    {
        PlayFor(2, _ => new MinimapScene().Self(120, 120, trail: (-1, 0)));
        PlayFor(3, _ => new MinimapScene().Minions(122, 120));
        Assert.False(_d.Seen);
    }

    // ── the classifier as support ──
    [Fact]
    public void An_ally_the_classifier_does_not_vouch_for_is_not_followed_into_the_far_field()
    {
        float[] Silent(IReadOnlyList<MinimapDetector.Blob> icons) => icons.Select(_ => 0f).ToArray();
        PlayFor(2, _ => new MinimapScene().Self(100, 100, trail: (-1, 0)), Silent);
        // ours vanishes, an ally walks in 30 px away (inside the jump radius, outside the near field)
        PlayFor(2, _ => new MinimapScene().Ally(130, 100), Silent);
        Assert.False(_d.Seen);
    }

    // Real game (#39, 18/12 capture, 05:17): Zed hidden a moment under an enemy icon at mid, the tracker jumped to a
    // teammate in the fountain. The model knew none of them (raw 0.007 there, under 0.001 elsewhere), but normalised
    // to the best icon in view 0.007 became 1.0, and the base exception let that re-acquire across the map.
    [Fact]
    public void A_teammate_the_model_barely_registers_is_not_reacquired_in_the_fountain()
    {
        float[] Noise(IReadOnlyList<MinimapDetector.Blob> icons) => icons.Select(b => b.Cy > 230 ? 0.007f : 0.0005f).ToArray();
        PlayFor(3, _ => new MinimapScene().Self(140, 120, trail: (-1, 0)).Ally(20, 252), Noise);
        for (int i = 0; i < 4; i++) // ours covered for under a second
        {
            var pos = Play(new MinimapScene().Ally(20, 252), Noise);
            Assert.False(_d.Seen, $"frame {i}: took the fountain teammate");
            Assert.True(pos is { } p && MinimapScene.ToPixel(p).x > 100);
        }
    }

    // Real game (#39, 18/12 capture, 09:04-09:35): out of the fountain the lock stayed on Heimerdinger walking top
    // while the model kept reading Zed mid (raw 0.25-0.55, Heimerdinger 0.000) for half a minute.
    [Fact]
    public void A_lock_on_a_walking_teammate_moves_to_the_icon_the_model_keeps_naming()
    {
        // no trail, no classifier yet: the scan can only guess, and takes the teammate first (raster order)
        Near(PlayFor(2, _ => new MinimapScene().Ally(60, 60).Ally(180, 160)), 60, 60);
        float[] Ours(IReadOnlyList<MinimapDetector.Blob> icons) => icons.Select(b => b.Cx > 120 ? 0.4f : 0f).ToArray();
        var pos = PlayFor(8, i => new MinimapScene().Ally(60, 60 + i / 2.0).Ally(180, 160), Ours);
        Near(pos, 180, 160);
    }

    [Fact]
    public void A_model_that_recognises_nothing_never_moves_the_lock()
    {
        Near(PlayFor(2, _ => new MinimapScene().Ally(60, 60).Ally(180, 160)), 60, 60);
        float[] Noise(IReadOnlyList<MinimapDetector.Blob> icons) => icons.Select(b => b.Cx > 120 ? 0.02f : 0f).ToArray();
        var pos = PlayFor(10, i => new MinimapScene().Ally(60, 60 + i / 2.0).Ally(180, 160), Noise);
        Assert.True(MinimapScene.ToPixel(pos!.Value).x < 100);
    }

    [Fact]
    public void An_icon_the_classifier_is_sure_of_is_reacquired_across_the_map()
    {
        float[] Sure(IReadOnlyList<MinimapDetector.Blob> icons) => icons.Select(b => b.Cx > 180 ? 0.95f : 0.01f).ToArray();
        PlayFor(2, _ => new MinimapScene().Self(60, 200, trail: (-1, 0)), Sure);
        var pos = PlayFor(3, _ => new MinimapScene().Ally(220, 60), Sure);
        Assert.True(_d.Seen);
        Near(pos, 220, 60);
    }

    // Review of #39: smoothed scores decay geometrically and stay above 0 for ~100 s after the model goes silent, so
    // "the model recognises something" stayed true and a movement path no longer vouched for a step out of the near field.
    [Fact]
    public void Once_the_model_goes_silent_a_step_with_our_movement_path_is_followed_again()
    {
        float[] Knows(IReadOnlyList<MinimapDetector.Blob> icons) => icons.Select(b => b.Cx < 150 ? 0.4f : 0.1f).ToArray();
        float[] Silent(IReadOnlyList<MinimapDetector.Blob> icons) => icons.Select(_ => 0f).ToArray();
        PlayFor(2, _ => new MinimapScene().Self(100, 100, trail: (-1, 0)).Ally(220, 220), Knows);
        PlayFor(3, _ => new MinimapScene().Self(100, 100, trail: (-1, 0)).Ally(220, 220), Silent);
        // a flash: 35 px, past the near field, inside the jump radius, its path drawn behind it
        var pos = PlayFor(1, _ => new MinimapScene().Self(135, 100, trail: (-1, 0)).Ally(220, 220), Silent);
        Assert.True(_d.Seen);
        Near(pos, 135, 100);
    }

    // Review of #39: Reset (game over) forgot isDead, so a game that ended with us dead started the next one frozen
    [Fact]
    public void A_reset_after_a_game_ended_dead_tracks_the_next_game()
    {
        PlayFor(2, _ => new MinimapScene().Self(100, 100, trail: (-1, 0)));
        _d.Dead = true;
        PlayFor(1, _ => new MinimapScene());
        _d.Reset();

        var pos = PlayFor(2, _ => new MinimapScene().Self(150, 150, trail: (-1, 0)));
        Assert.True(_d.Seen);
        Near(pos, 150, 150);
    }

    // Review of #39: isDead flipped late (or our icon hidden in the fountain), the 15 s base-only window after respawn
    // refused every icon outside the base, ours included: muted for 15 s.
    [Fact]
    public void A_respawn_with_nobody_in_our_base_does_not_wait_15_s_to_find_us_walking_out()
    {
        PlayFor(2, _ => new MinimapScene().Self(100, 100, trail: (-1, 0)));
        _d.Dead = true;
        PlayFor(3, _ => new MinimapScene());
        _d.Dead = false;
        // already out of the fountain (bottom-left), walking up the lane with our path behind us
        var pos = PlayFor(3, i => new MinimapScene().Self(90, 190 - i / 4.0, trail: (0, 1)));
        Assert.True(_d.Seen);
        Assert.True(MinimapScene.ToPixel(pos!.Value).x is > 85 and < 95);
    }

    // ── our icon merged with something else (#39, 18/12 capture: 03:24 mid minions, 23:58 / 27:36 base turrets) ──
    [Fact]
    public void Our_icon_touching_a_minion_line_is_still_found_and_locked()
    {
        MinimapScene Scene(int _)
        {
            var s = new MinimapScene().Ally(60, 60).Self(150, 150, trail: (-1, 0));
            for (int k = 0; k < 6; k++) s.Disc(163 + 5 * k, 150, 2, MinimapScene.Teal); // touches our ring
            return s;
        }
        Assert.Empty(MinimapDetector.FindIcons(Scene(0).Rgba, MinimapScene.Size, MinimapScene.Size, MinimapScene.IconDiam)
            .Where(b => b.Cx > 120 && b.Width <= MinimapScene.IconDiam * 1.6f)); // the plain filter sees no icon there

        var pos = PlayFor(2, Scene);
        Assert.True(_d.Seen);
        Near(pos, 150, 150);
    }

    // ── an enemy icon drawn over ours (#39, 18/12 capture: 24:09, 25:58, 28:04 teamfights) ──
    // LoLProxChat tracking.ts occlusionStep (f78993a): ours shrank under an enemy's, then vanished: we are under it
    [Fact]
    public void Covered_by_an_enemy_icon_we_hold_under_it_and_keep_being_sent()
    {
        PlayFor(2, _ => new MinimapScene().Ally(150, 176).Self(150, 150, trail: (-1, 0)));
        for (int i = 0; i <= 6; i++) Play(new MinimapScene().Ally(150, 176).Self(150, 150).EnemyOnTop(180 - 5 * i, 150));
        for (int i = 0; i < 14; i++) // 3 s under it
        {
            var pos = Play(new MinimapScene().Ally(150, 176).Self(150, 150).EnemyOnTop(150, 150));
            Assert.True(_d.Seen, $"frame {i}: given up");
            Near(pos, 150, 150, 6);
        }
        Near(Play(new MinimapScene().Ally(150, 176).Self(150, 150).EnemyOnTop(180, 150)), 150, 150);
    }

    // 18/12 capture, 25:58 - 26:14: ours gone in a fight, the teammate that had been standing beside it was taken
    // on continuity alone (inside the near field). An icon that carries on one that was beside ours is that teammate.
    [Fact]
    public void When_ours_vanishes_the_teammate_beside_it_is_not_taken_for_it()
    {
        for (int i = 0; i < 10; i++) Play(new MinimapScene().Self(100 + 4 * i, 150, trail: (-1, 0)).Ally(126 + 4 * i, 150));
        for (int i = 0; i < 8; i++) // ours gone (recall), the teammate walks on
        {
            var pos = Play(new MinimapScene().Ally(162 + 4 * i, 150));
            Assert.False(_d.Seen, $"frame {i}: followed the teammate");
            if (pos is { } p) Assert.True(MinimapScene.ToPixel(p).x < 160, $"frame {i}: moved onto the teammate");
        }
    }

    // ── every icon followed, ours a track identity (#39 "puis mieux") ──
    // Real 2-player test (19/12, Release): stacked with the enemy player walking into a bush, one tracker sat about an
    // icon off for minutes, sometimes frozen 8 s. Under a walking enemy icon the hold must walk with it, and when the
    // enemy is gone the icon under it is ours, not the teammate standing where the stack began.
    [Fact]
    public void Walking_under_an_enemy_icon_then_it_vanishes_we_end_on_ours_not_a_neighbour()
    {
        PlayFor(2, _ => new MinimapScene().Ally(150, 180).Self(150, 150, trail: (-1, 0)));
        for (int i = 0; i <= 6; i++) Play(new MinimapScene().Ally(150, 180).Self(150, 150).EnemyOnTop(180 - 5 * i, 150));
        (float x, float y)? pos = null;
        for (int i = 0; i < 40; i++) // 9 s walking right together, ours hidden under the enemy's icon
        {
            pos = Play(new MinimapScene().Ally(150, 180).Self(150 + i, 150).EnemyOnTop(150 + i, 150));
            Assert.True(_d.Seen, $"frame {i}: given up");
            Near(pos, 150 + i, 150, 6);
        }
        for (int i = 0; i < 10; i++) pos = Play(new MinimapScene().Ally(150, 180).Self(190 + i, 150)); // the enemy entered the bush
        Assert.True(_d.Seen);
        Near(pos, 199, 150);
    }

    // Walking through a teammate standing still: merged in the middle, we come out on the far side
    [Fact]
    public void Walking_through_a_teammate_we_come_out_on_the_far_side_with_the_lock()
    {
        const double y = 150, mate = 150;
        PlayFor(2, _ => new MinimapScene().Ally(mate, y).Self(90, y, trail: (-1, 0)));
        (float x, float y)? pos = null;
        for (int i = 0; i <= 120; i++) // 4.5 px/s, 26 s, from 90 to 210
        {
            double x = 90 + i;
            pos = Play(new MinimapScene().Ally(mate, y).Self(x, y)); // no movement path drawn
            if (Math.Abs(x - mate) > 30) Near(pos, x, y, 4);
        }
        Near(pos, 210, y);
    }

    // A teammate walking glued beside us (a bot following us down a lane), locked first: once the skin match names
    // ours (SkinAwareScorer: ours SelfRaw, a teammate's 0 and IsTeammate) the lock moves within a few seconds
    [Fact]
    public void A_wrong_lock_on_a_teammate_walking_beside_us_moves_to_ours_on_skin_evidence()
    {
        double k = 0; // the pair's walk so far, px
        MinimapScene Scene(int _) { k += 0.5; return new MinimapScene().Ally(100 + k, 150).Ally(126 + k, 150); }
        var pos = PlayFor(2, Scene);
        Near(pos, 100 + k, 150, 4); // raster order: the scan takes the left one, the teammate
        float[] Skins(IReadOnlyList<MinimapDetector.Blob> icons) => icons.Select(b => b.Cx > 113 + k ? 0.95f : 0f).ToArray();
        _d.IsTeammate = (x, y, _, _) => x < 113 + k;
        pos = PlayFor(4, Scene, Skins);
        Near(pos, 126 + k, 150, 4);
    }

    // 19/12 2-player test: the wrong position outlived a death. Locked on the teammate beside us, we both die and
    // respawn together in the fountain: the skin match names ours there and the lock is on it within seconds.
    [Fact]
    public void A_wrong_lock_does_not_survive_a_death_once_the_skin_match_names_ours()
    {
        Near(PlayFor(2, _ => new MinimapScene().Ally(100, 150).Ally(126, 150)), 100, 150, 4); // the teammate (raster order)
        _d.Dead = true;
        PlayFor(10, _ => new MinimapScene());
        _d.Dead = false;
        float[] Skins(IReadOnlyList<MinimapDetector.Blob> icons) => icons.Select(b => b.Cy < 240 ? 0.95f : 0f).ToArray();
        _d.IsTeammate = (x, y, _, _) => y >= 240;
        var pos = PlayFor(3, i => new MinimapScene().Ally(40 + i / 4.0, 255).Self(25, 230), Skins);
        Assert.True(_d.Seen);
        Near(pos, 25, 230);
    }

    // The other half: after walking under it, the enemy goes one way and we the other; the hold must not follow it
    [Fact]
    public void Walking_out_from_under_an_enemy_icon_the_lock_stays_with_us()
    {
        PlayFor(2, _ => new MinimapScene().Self(150, 150, trail: (-1, 0)));
        for (int i = 0; i <= 6; i++) Play(new MinimapScene().Self(150, 150).EnemyOnTop(180 - 5 * i, 150));
        for (int i = 0; i < 10; i++) Play(new MinimapScene().Self(150 + i, 150).EnemyOnTop(150 + i, 150));
        (float x, float y)? pos = null;
        for (int i = 1; i <= 20; i++) // apart at 2 px a frame each way (no movement path)
        {
            var s = new MinimapScene().Self(160 - 2 * i, 150);
            pos = Play(2 * i < MinimapScene.IconDiam ? s.EnemyOnTop(160 + 2 * i, 150) : s.Enemy(160 + 2 * i, 150));
        }
        Assert.True(_d.Seen);
        Near(pos, 120, 150);
    }
    // Review of #39: the model moved a wrong lock onto ours, but the lock kept the teammate's track as "ours" and
    // our icon flagged as someone else's; once the model went quiet it was let go, and the rescan took the teammate.
    [Fact]
    public void Once_the_model_has_moved_a_wrong_lock_to_ours_it_stays_on_it_when_the_model_goes_quiet()
    {
        MinimapScene Scene(int _) => new MinimapScene().Ally(100, 150).Ally(126, 150); // standing side by side
        Near(PlayFor(2, Scene), 100, 150, 4); // raster order: the teammate
        float[] Ours(IReadOnlyList<MinimapDetector.Blob> icons) => icons.Select(b => b.Cx > 113 ? 0.4f : 0f).ToArray();
        Near(PlayFor(5, Scene, Ours), 126, 150, 4);
        float[] Quiet(IReadOnlyList<MinimapDetector.Blob> icons) => new float[icons.Count];
        for (int i = 0; i < 36; i++) // 8 s
        {
            var pos = Play(Scene(i), Quiet);
            Assert.True(_d.Seen, $"frame {i}: lost");
            Near(pos, 126, 150, 4);
        }
    }

    // Review of #39: we and a teammate walk through each other; merged, then split, the tracks can swap ids. The
    // icon split off beside ours was flagged as someone else's the same frame, so when it was ours even the model
    // naming it could not take the lock back (a weak reading, under the raw score that overrides the flag).
    [Fact]
    public void Walking_through_a_moving_teammate_the_model_takes_the_lock_back_after_the_split()
    {
        const double y = 150;
        double us = 80;
        float[] Weak(IReadOnlyList<MinimapDetector.Blob> icons) => icons.Select(b => Math.Abs(b.Cx - us) < 6 ? 0.15f : 0f).ToArray();
        PlayFor(2, _ => new MinimapScene().Ally(200, y).Self(80, y, trail: (-1, 0)), Weak);
        (float x, float y)? pos = null;
        for (int i = 0; i <= 60; i++) // both 2 px a frame, towards each other then apart, no movement path
        {
            us = 80 + 2 * i;
            pos = Play(new MinimapScene().Ally(200 - 2 * i, y).Self(us, y), Weak);
        }
        Assert.True(_d.Seen);
        Near(pos, us, y, 4);
    }
}
