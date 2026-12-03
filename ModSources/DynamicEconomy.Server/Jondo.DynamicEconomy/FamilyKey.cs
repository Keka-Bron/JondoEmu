namespace Jondo.DynamicEconomy;

/// <summary>
/// Clé de famille d'une annonce du stock FM, telle qu'enregistrée dans equipment-family-state.json : GID, profil
/// (« Simulateur Naturel » pour un jet craft, « FM|profil|objectif » pour un jet forgé), version du kit. Les champs Quality et
/// Optimization valent toujours 0 et « none » : ils gardent le format des fichiers d'état existants.
/// </summary>
public sealed record FamilyKey(int Gid, string Profile, int Quality, string Optimization, string PlanFingerprint);
