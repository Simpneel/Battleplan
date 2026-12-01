using Godot;
using System.Collections.Generic;

// =====================================================================================================
// Bullets — moves and draws every bullet sprite in the battle.
//
// Bullets are only for looks: damage comes from the drain formula in Combat.cs.
//
// Performance: instead of making a separate Godot node for every bullet (slow when hundreds are flying),
// all bullets are kept in one list and this one node moves and draws them all. Where a bullet stops is
// worked out once, when it's fired (Map.Raycast), because walls and boulders never move.
// =====================================================================================================
public partial class Bullets : Node2D
{
    private const float BulletSpeed = 1600f; // pixels per second (100 m/s) — slow enough to see as tracers

    // Everything we need to know about one flying bullet.
    // (A "struct" is a small bundle of values, copied when you assign it.)
    private struct Bullet
    {
        public Vector2 Position;
        public Vector2 Velocity;       // direction and speed, in pixels per second
        public float SecondsLeft;      // when this reaches 0 the bullet has arrived and disappears
        public Texture2D Sprite;
    }

    private readonly List<Bullet> _bullets = new List<Bullet>();
    private Map _map;

    // The four bullet pictures: friendly small, friendly large, enemy small, enemy large.
    private Texture2D _friendlySmall, _friendlyLarge, _enemySmall, _enemyLarge;

    // How many bullets are flying right now (the stress test reads this).
    public int Count
    {
        get { return _bullets.Count; }
    }

    public override void _Ready()
    {
        _map = GetNode<Map>("../Map");
        _friendlySmall = GD.Load<Texture2D>("res://assets/sprites/bullets/bullet_green_1.png");
        _friendlyLarge = GD.Load<Texture2D>("res://assets/sprites/bullets/bullet_green_2.png");
        _enemySmall = GD.Load<Texture2D>("res://assets/sprites/bullets/bullet_red_1.png");
        _enemyLarge = GD.Load<Texture2D>("res://assets/sprites/bullets/bullet_red_2.png");
    }

    // Launches one bullet from 'from' toward 'target'. size: 1 = small (rifle, medic), 2 = large (machine gun).
    // Returns true if cover stops the bullet before it reaches the target.
    public bool Fire(Vector2 from, Vector2 target, bool isEnemy, int size)
    {
        Vector2 stopPoint;
        bool blockedByCover = _map.Raycast(from, target, Blocks.Bullets, out stopPoint);

        float distance = from.DistanceTo(stopPoint);
        if (distance < 1) return blockedByCover; // too short to see

        Bullet bullet = new Bullet();
        bullet.Position = from;
        bullet.Velocity = (stopPoint - from) / distance * BulletSpeed;
        bullet.SecondsLeft = distance / BulletSpeed;
        bullet.Sprite = PickSprite(isEnemy, size);
        _bullets.Add(bullet);
        return blockedByCover;
    }

    private Texture2D PickSprite(bool isEnemy, int size)
    {
        if (isEnemy)
        {
            if (size == 2) return _enemyLarge;
            return _enemySmall;
        }
        if (size == 2) return _friendlyLarge;
        return _friendlySmall;
    }

    // Godot calls this every drawn frame: move every bullet and remove the ones that arrived.
    public override void _Process(double delta)
    {
        float seconds = (float)delta;

        // Go backwards through the list so removing a bullet doesn't skip the next one.
        for (int i = _bullets.Count - 1; i >= 0; i--)
        {
            Bullet bullet = _bullets[i];
            bullet.Position += bullet.Velocity * seconds;
            bullet.SecondsLeft -= seconds;

            if (bullet.SecondsLeft > 0)
            {
                _bullets[i] = bullet; // save the moved bullet back (structs are copies)
                continue;
            }

            // Performance: remove by moving the last bullet into this slot, then dropping the last slot.
            // Much faster than RemoveAt(i), and the order of bullets doesn't matter.
            _bullets[i] = _bullets[_bullets.Count - 1];
            _bullets.RemoveAt(_bullets.Count - 1);
        }

        QueueRedraw(); // ask Godot to call _Draw again
    }

    public override void _Draw()
    {
        foreach (Bullet bullet in _bullets)
        {
            // Rotate the sprite to point along its flight (the sprites are drawn pointing up, hence + 90°).
            float angle = bullet.Velocity.Angle() + Mathf.Pi / 2;
            DrawSetTransform(bullet.Position, angle);
            DrawTexture(bullet.Sprite, -bullet.Sprite.GetSize() / 2);
        }
        DrawSetTransform(Vector2.Zero); // reset so nothing else is drawn rotated
    }
}
