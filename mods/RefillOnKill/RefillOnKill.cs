using System.Text.Json.Serialization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace RefillOnKill;

public class RefillConfig : BasePluginConfig
{
    [JsonPropertyName("refill_clip")] public bool RefillClip { get; set; } = true;          // llenar cargador al matar
    [JsonPropertyName("health_per_kill")] public int HealthPerKill { get; set; } = 10;      // vida extra por kill
    [JsonPropertyName("health_per_headshot")] public int HealthPerHeadshot { get; set; } = 10; // vida extra si es headshot (en vez de la normal)
    [JsonPropertyName("max_health")] public int MaxHealth { get; set; } = 100;              // tope de vida
}

// Estilo servidor warmup: al matar, cargador lleno y +vida.
public class RefillOnKill : BasePlugin, IPluginConfig<RefillConfig>
{
    public override string ModuleName => "RefillOnKill";
    public override string ModuleVersion => "1.1.0";
    public override string ModuleAuthor => "local";

    public RefillConfig Config { get; set; } = new();
    public void OnConfigParsed(RefillConfig config) => Config = config;

    public override void Load(bool hotReload)
    {
        RegisterEventHandler<EventPlayerDeath>((@event, info) =>
        {
            var attacker = @event.Attacker;
            if (attacker == null || !attacker.IsValid || attacker == @event.Userid) return HookResult.Continue;

            var pawn = attacker.PlayerPawn.Value;
            if (pawn == null || !pawn.IsValid || pawn.LifeState != (byte)LifeState_t.LIFE_ALIVE) return HookResult.Continue;

            // Vida
            int bonus = @event.Headshot ? Config.HealthPerHeadshot : Config.HealthPerKill;
            if (bonus > 0 && pawn.Health < Config.MaxHealth)
            {
                pawn.Health = Math.Min(pawn.Health + bonus, Config.MaxHealth);
                Utilities.SetStateChanged(pawn, "CBaseEntity", "m_iHealth");
            }

            // Cargador
            var weapons = pawn.WeaponServices?.MyWeapons;
            if (Config.RefillClip && weapons != null)
            {
                foreach (var handle in weapons)
                {
                    var weapon = handle.Value;
                    if (weapon == null || !weapon.IsValid) continue;
                    var data = weapon.As<CCSWeaponBase>().VData;
                    if (data == null || data.MaxClip1 <= 0) continue; // cuchillo, granadas...

                    weapon.Clip1 = data.MaxClip1;
                    Utilities.SetStateChanged(weapon, "CBasePlayerWeapon", "m_iClip1");
                }
            }
            return HookResult.Continue;
        });
    }
}
