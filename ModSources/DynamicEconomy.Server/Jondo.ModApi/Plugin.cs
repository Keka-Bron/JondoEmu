namespace Jondo.ModApi;

/// <summary>Contrat initial : les plugins sont chargés une fois par démarrage.</summary>
public interface IPlugin
{
    string Id { get; }
    void Start(IPluginContext context);
}

public interface IPluginContext
{
    /// <summary>Transforme le message de bienvenue envoyé lors d'une entrée dans le monde.</summary>
    void TransformWelcomeMessage(Func<string, string> transform);
    string PluginDirectory { get; }
    string DataDirectory => PluginDirectory;
    /// <summary>
    /// Réglages du plugin fournis par l'hôte (JSON), quand il les gère lui-même ; null : le plugin lit le config.json de son dossier.
    /// </summary>
    string? SettingsJson => null;
    void TransformGlobalCooldown(Func<int, int, int> transform);
    void WhenMarketplaceReady(Action<IMarketplace> callback);
    void SetMarketReferencePrices(IReadOnlyDictionary<int,long> prices) { }
    /// <summary>
    /// Commande de chat « .nom » (ou « /nom » si le client la transmet), traitée avant les commandes natives.
    /// Le gestionnaire reçoit le compte et les arguments, et renvoie la réponse affichée au seul auteur.
    /// Il s'exécute sur le fil réseau : il doit rester bref et déléguer le travail lourd.
    /// Aucun contrôle de rôle n'est appliqué par l'hôte.
    /// </summary>
    void RegisterChatCommand(string name, Func<long, string, string> handler) { }
    /// <summary>
    /// Achat d'une annonce dans un HDV, par un joueur, quel que soit le vendeur.
    /// Appelé juste après que Jondo a retiré le lot et enregistré la vente, hors de son verrou du marché, sur le fil réseau de l'acheteur :
    /// le gestionnaire doit rendre la main aussitôt et confier tout travail (publication, lecture du marché) à son propre fil.
    /// La vente peut encore être annulée si le lot ne peut pas entrer dans le sac de l'acheteur (Jondo remet alors l'annonce en vente) :
    /// traiter l'événement comme un signal de réconciliation, jamais comme une vente définitive.
    /// Un gestionnaire en échec est journalisé sans empêcher l'achat ni les autres gestionnaires.
    /// </summary>
    void OnMarketplacePurchase(Action<MarketPurchase> handler) { }
    /// <summary>
    /// Mise en vente d'un lot dans un HDV, ou changement de son prix, quel que soit le vendeur (joueur ou plugin).
    /// Appelé juste après l'enregistrement de l'annonce, hors du verrou du marché, sur le fil réseau du vendeur, avant que
    /// Jondo n'ait fini de répondre au client : le gestionnaire doit rendre la main aussitôt et différer tout achat ou message.
    /// </summary>
    void OnMarketplaceListed(Action<MarketListed> handler) { }
    void Log(string message);
}

/// <summary>Annonce mise en vente (ou prix changé si PriceChanged) : HDV, annonce, compte et personnage du vendeur, objet, taille du lot, prix total.</summary>
public record MarketListed(int HouseId, int ListingId, long SellerAccountId, long SellerCharacterId, int ItemId, int Quantity, long Price, bool PriceChanged,
    long? PaidToMarket = null, bool PlayerCrafted = false);

/// <summary>Annonce achetée par un acheteur système : identifiant, compte du vendeur payé, objet, taille du lot, prix payé.</summary>
public record MarketBuyResult(int ListingId, long SellerAccountId, int ItemId, int Quantity, long Price);

/// <summary>
/// Achat d'une annonce précise par un acheteur système, comme un joueur : la vente est enregistrée, le prix versé à la banque
/// du vendeur et le vendeur prévenu par Jondo ; l'objet n'est remis à personne (il disparaît du monde) et l'acheteur n'est pas débité.
/// Null si l'annonce n'existe plus, si son prix a changé ou si une annonce moins chère de la même offre passe avant.
/// </summary>
public interface IMarketplaceBuyer
{
    MarketBuyResult? BuyListing(int houseId, int listingId, long price, MarketSeller buyer);
}

public interface IMarketplaceEquipmentBuyer
{
    bool SupportsEquipmentBuyback { get; }
    int CraftBuybackCount(long sellerAccountId, MarketSeller buyer, DateTimeOffset since);
    MarketBuyResult? BuyEquipment(int listingId, long price, MarketSeller buyer, int? quota, DateTimeOffset since);
}

/// <summary>Message serveur (notice) affiché à un personnage connecté ; faux s'il n'est pas en jeu.</summary>
public interface IPlayerNotices
{
    bool SendNotice(long characterId, string text);
}

/// <summary>Toutes les annonces des HDV demandés, tous vendeurs confondus (lecture de l'état mémoire de Jondo).</summary>
public interface IMarketplaceSnapshot
{
    IReadOnlyList<OwnedCatalogListing> SnapshotListings(IReadOnlyCollection<int> houseIds);
}

/// <summary>Annonce achetée : HDV, identifiant de l'annonce, compte du vendeur, objet, taille du lot, prix total, personnage acheteur.</summary>
public record MarketPurchase(int HouseId, int ListingId, long SellerAccountId, int ItemId, int Quantity, long Price, long BuyerCharacterId);

public record MarketSeller(long AccountId, long CharacterId);
public record MarketListing(int Id, int ItemId, int Quantity, long Price);

public record RecipePart(int ItemId, int Quantity);
public record MarketRecipe(int ResultId, IReadOnlyList<RecipePart> Ingredients);

/// <summary>Capacite optionnelle : catalogue charge par Jondo, sans acces direct a sa base.</summary>
public interface IRecipeCatalog
{
    IReadOnlyList<MarketRecipe> Recipes();
}

/// <summary>Retrait definitif de stock synthetique appartenant au vendeur du plugin.</summary>
public interface ISyntheticListingControl
{
    void RemoveUnpricedListing(int houseId, MarketSeller seller, MarketListing listing);
}

/// <summary>
/// Retrait par lot des annonces du vendeur : un seul parcours de ses annonces, une ligne de journal par lot.
/// Renvoie les identifiants réellement retirés ; s'arrête à la première incohérence (propriété, objet, quantité).
/// </summary>
public interface ISyntheticListingBatchControl
{
    IReadOnlyList<int> RemoveListings(int houseId, MarketSeller seller, IReadOnlyList<MarketListing> listings);
}

public record EquipmentToPublish(GeneratedEquipment Item, long Price);

/// <summary>Un lot à publier ; <paramref name="Level"/> : niveau d'un familier ou d'une monture, fabriqué par l'hôte (null : objet tel que le modèle le donne).</summary>
public record CatalogToPublish(int HouseId, int ItemId, int Quantity, long Price, int ExpectedEffects, int? Level = null);

/// <summary>Niveaux des familiers et des montures, selon l'hôte : celui d'un objet neuf et le plus haut atteignable ; null pour un autre objet.</summary>
public interface ICatalogGrowth
{
    (int Min, int Max)? GrowthLevels(int itemId);
}
/// <summary>Résultat d'une annonce de catalogue groupée : identifiant, ou refus natif (objet non accepté, effets indisponibles...).</summary>
public record CatalogPublishResult(int ListingId, string? Refusal);

/// <summary>Publication groupée d'annonces de catalogue (tous HDV, toutes tailles de lot), en transactions groupées si disponibles.</summary>
public interface IBulkCatalogMarket
{
    IReadOnlyList<CatalogPublishResult> PublishCatalogBatch(MarketSeller seller, IReadOnlyList<CatalogToPublish> items);
}

/// <summary>
/// Publication groupée d'équipements préparés : identifiants dans l'ordre des éléments. Le host écrit tout en une transaction
/// sous le verrou du marché natif quand ses internes sont vérifiés, et revient sinon à la publication annonce par annonce.
/// </summary>
public interface IBulkEquipmentMarket
{
    IReadOnlyList<int> PublishEquipmentBatch(int houseId, MarketSeller seller, IReadOnlyList<EquipmentToPublish> items);
    /// <summary>Vrai si les transactions groupées sont actives (internes natifs vérifiés).</summary>
    bool BulkTransactions { get; }
}

public record ResourceTemplate(int Id, int Type, int Level, int Flags, int EffectsCount, bool HasBoundMarker = false);
public record LotSourceEvidence(IReadOnlySet<int> Harvested, IReadOnlySet<int> SimpleRunes, IReadOnlySet<int> BossDrops, IReadOnlySet<int>? Runes = null, IReadOnlySet<int>? ExclusiveBoss50 = null);
public interface ILotSourceCatalog
{
    LotSourceEvidence LotSources();
}
public record MarketSale(long Id, int ItemId, int Quantity, long BuyerCharacterId, long SoldAt);
public interface IMarketSalesFeed
{
    long LatestSaleId(long sellerAccountId);
    IReadOnlyList<MarketSale> SalesAfter(long sellerAccountId,long lastId,int limit,long settledBeforeUnix);
}
public record MarketHouseInfo(int Id, int MaxItemLevel, int MaxListings, IReadOnlyList<int> Types, IReadOnlyList<int> Lots);
public record OwnedMarketListing(long AccountId, int Id, int ItemId, int Quantity, long Price);
public interface IResourceBootstrapNative
{
    IReadOnlyList<ResourceTemplate> ResourceTemplates();
    MarketHouseInfo ResourceHouse();
    IReadOnlyList<OwnedMarketListing> SnapshotResourceListings(IReadOnlyList<long> accountIds);
}

/// <summary>Une annonce du vendeur ; <paramref name="Level"/> : niveau lu dans ses effets (familier, monture), null sinon.</summary>
public record OwnedCatalogListing(int HouseId, long AccountId, int Id, int ItemId, int Quantity, long Price, int? Level = null,
    long? PaidToMarket = null, bool PlayerCrafted = false);
public sealed class UnsupportedCatalogItemException(string message) : Exception(message);
public interface ICompleteCatalogNative
{
    IReadOnlyList<MarketHouseInfo> CatalogHouses();
    IReadOnlyList<OwnedCatalogListing> SnapshotCatalogListings(long accountId);
    void PublishCatalogItem(int houseId, MarketSeller seller, int itemId, int quantity, long price, int expectedEffects);
}
public interface ICatalogStackability
{
    bool CanStackCatalogItem(int itemId);
}

/// <summary>Generation native experimentale, sans creation d'objet ni mise en vente.</summary>
public interface INativeForgemagic
{
    string RollAndApply(int itemId, IReadOnlyList<int> runeIds, int seed);
}

public record EquipmentRange(int EffectId, int Min, int Max, bool LowerIsBetter);
public record EquipmentStat(int EffectId, long Value);
public record GeneratedEquipment(string Token, int ItemId, IReadOnlyList<EquipmentRange> Ranges, IReadOnlyList<EquipmentStat> Stats)
{
    public string SerializedEffects { get; init; } = "";
}

/// <summary>
/// Finitions d'un équipement avant sa mise en vente, faites par l'hôte avec ses propres règles : signature d'artisan (comme la
/// rune de signature) et arme de chasse (armes seulement).
/// </summary>
public interface IEquipmentFinishing
{
    /// <summary>Vrai si l'objet inflige des dommages d'arme.</summary>
    bool IsWeapon(int gid);

    /// <summary>Vrai si l'arme inflige des dommages Neutre d'arme (effet 100), que la forgemagie peut changer d'élément.</summary>
    bool HasNeutralDamage(int gid);

    /// <summary>
    /// L'équipement signé (<paramref name="signature"/> non nul), rendu arme de chasse (<paramref name="hunting"/>, armes seulement)
    /// et dont les dommages Neutre d'arme passent dans l'élément <paramref name="damageEffect"/> (96 Eau, 97 Terre, 98 Air, 99 Feu ;
    /// null ou 100 : inchangés), au rendement de la potion la plus forte.
    /// </summary>
    GeneratedEquipment Finish(GeneratedEquipment item, string? signature, bool hunting, int? damageEffect = null);
}

public interface IEquipmentMarket
{
    int GetEquipmentLevel(int itemId);
    GeneratedEquipment GenerateEquipment(int itemId, IReadOnlyList<int> runeIds, int seed);
    void PublishEquipment(int houseId, MarketSeller seller, GeneratedEquipment generated, long price);
    void DiscardEquipment(GeneratedEquipment generated);
}

public record EquipmentListing(int Id,int ItemId,long Price,string Effects);
public record PlayerMarketSale(int ItemId,int Quantity,long Price,long SoldAt);
public record NativeTemplateLine(int EffectId,int Min,int Max,int NativeValue);
public record SimulatorTemplateLine(NativeTemplateLine Line, bool Malus, bool ScalarWeighted);
public record SimulatorTemplate(int Gid, int Level, IReadOnlyList<SimulatorTemplateLine> Lines);
public interface ISimulatorEquipmentTemplates
{
    SimulatorTemplate GetSimulatorTemplate(int gid);
    GeneratedEquipment PrepareNaturalEquipment(int gid, int seed);
}
/// <summary>
/// Jet forgé sur la base du jet natif à seed égale : valeurs remplacées (lignes FM et malus),
/// lignes autorisées au-delà du maximum natif (over) et lignes ajoutées absentes du template (exo).
/// </summary>
public interface IForgedEquipmentMarket
{
    GeneratedEquipment PrepareForgedEquipment(int itemId, int seed, IReadOnlyList<NativeTemplateLine> expectedTemplate,
        IReadOnlyDictionary<int,int> values, IReadOnlySet<int> overEffects, IReadOnlyDictionary<int,int> addedEffects);
}
public interface ICalibratedEquipmentMarket
{
    IReadOnlyList<EquipmentListing> EquipmentListings(int houseId,long sellerAccountId);
    GeneratedEquipment PrepareVerifiedEquipment(int itemId,int seed,IReadOnlyList<int> runeIds,string expectedEffects);
    GeneratedEquipment PreparePlannedEquipment(int itemId,int seed,IReadOnlyList<NativeTemplateLine> expectedTemplate,IReadOnlyDictionary<int,int> values);
    int PublishTrackedEquipment(int houseId,MarketSeller seller,GeneratedEquipment generated,long price);
    IReadOnlyList<PlayerMarketSale> RecentPlayerSales(long excludedSellerAccountId,long sinceUnix,int limit);
}

/// <summary>Operations HDV natives disponibles apres l'initialisation du serveur TEST.</summary>
public interface IMarketplace
{
    MarketSeller EnsureSeller(string login, string characterName);
    IReadOnlyList<MarketListing> Listings(int houseId, long accountId);
    void Add(int houseId, MarketSeller seller, int itemId, int quantity, long price);
    void ChangePrice(int houseId, long accountId, int listingId, long price);
}
