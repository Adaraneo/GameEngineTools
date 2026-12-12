-- schema.sql
-- World database schema for GameEngineTools.
-- Run on every startup — all statements are idempotent (IF NOT EXISTS / INSERT OR IGNORE).
-- Copyright (c) 50PSoftware

PRAGMA foreign_keys = ON;

-- ── Schema version ────────────────────────────────────────────────────────────
-- Increment Version when the schema changes. Used by SqliteWorldDatabase
-- to detect whether a migration is needed.

CREATE TABLE IF NOT EXISTS SchemaVersion (
    Version   INTEGER NOT NULL,
    AppliedAt TEXT    NOT NULL  -- ISO-8601 UTC timestamp for diagnostics
);

-- ── Social Norms ──────────────────────────────────────────────────────────────
-- Defines social norm contexts attachable to locations.
-- Kind must match a valid SocialNormKind enum value (TEXT, case-insensitive parse).
-- RelationalModel is optional — NULL means no relational model override.
-- CultureId and ValidFromYear/ValidToYear are reserved for future cultural evolution.

CREATE TABLE IF NOT EXISTS SocialNorms (
    Id                      TEXT    PRIMARY KEY,
    DisplayName             TEXT    NOT NULL,
    Kind                    TEXT    NOT NULL,
    Severity                REAL    NOT NULL CHECK (Severity BETWEEN 0.0 AND 1.0),
    EnforcementProbability  REAL    NOT NULL CHECK (EnforcementProbability BETWEEN 0.0 AND 1.0),
    RelationalModel         TEXT,
    CultureId               TEXT,
    ValidFromYear           INTEGER,
    ValidToYear             INTEGER
);

-- ── Locations ─────────────────────────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS Locations (
    Id              TEXT    PRIMARY KEY,
    DisplayName     TEXT    NOT NULL,
    Type            TEXT    NOT NULL,
    Region          TEXT    NOT NULL DEFAULT '',
    BaseNoise       REAL    NOT NULL DEFAULT 0.1,
    NoisePerPerson  REAL    NOT NULL DEFAULT 0.02,
    Capacity        INTEGER NOT NULL DEFAULT 20,
    AllowsPrivacy   INTEGER NOT NULL DEFAULT 0,  -- 0 = false, 1 = true
    Terrain         TEXT    NOT NULL DEFAULT 'Indoor',
    DangerLevel     REAL    NOT NULL DEFAULT 0.0,
    AllowsPickup    INTEGER NOT NULL DEFAULT 1,  -- 0 = false, 1 = true
    NormId          TEXT    REFERENCES SocialNorms(Id),  -- nullable
    X               REAL    NOT NULL DEFAULT 0.0,  -- local 2D world-space position, meters
    Y               REAL    NOT NULL DEFAULT 0.0,
    AltitudeMeters  REAL    NOT NULL DEFAULT 0.0,  -- elevation above sea level; authored by TerrainEditor
    TemperatureCelsius REAL NOT NULL DEFAULT 0.0,  -- from WorldGen's lat/altitude climate model
    Humidity        REAL    NOT NULL DEFAULT 0.0   -- [0,1], from WorldGen's climate model
);

-- ── Connections ───────────────────────────────────────────────────────────────
-- Directed adjacency graph. For a bidirectional edge, declare both directions.

CREATE TABLE IF NOT EXISTS Connections (
    FromId          TEXT NOT NULL REFERENCES Locations(Id),
    ToId            TEXT NOT NULL REFERENCES Locations(Id),
    DistanceMeters  REAL NOT NULL,
    PRIMARY KEY (FromId, ToId)
);

-- ── World Objects ─────────────────────────────────────────────────────────────
-- HeldBy     NULL = object is at its location; TEXT = holder HumanId GUID.
-- ConsumedAt NULL = available; INTEGER = WDateTime.WorldTicks of consumption.
-- Price      NULL = free/foraged; REAL = shop price (food-economy Tier 2).
-- ShopId     NULL when Price is NULL; TEXT = owning shop id (Tier 2).

CREATE TABLE IF NOT EXISTS WorldObjects (
    Id                TEXT    PRIMARY KEY,
    DisplayName       TEXT    NOT NULL,
    Category          TEXT    NOT NULL,
    LocationId        TEXT    NOT NULL REFERENCES Locations(Id),
    HeatSignature     REAL    NOT NULL DEFAULT 0.0,
    AmbientNoise      REAL    NOT NULL DEFAULT 0.0,
    BlocksLineOfSight INTEGER NOT NULL DEFAULT 0,
    IsAvailable       INTEGER NOT NULL DEFAULT 1,
    IsPickable        INTEGER NOT NULL DEFAULT 0,
    WeightGrams       INTEGER NOT NULL DEFAULT 0,
    ItemTypeId        TEXT            DEFAULT NULL,  -- the item a fixture is about: what a production site makes, what a shop counter trades; NULL for an ordinary object
    Respawns          INTEGER NOT NULL DEFAULT 0,
    RespawnMinutes    INTEGER NOT NULL DEFAULT 1440,
    Price             REAL            DEFAULT NULL,
    ShopId            TEXT            DEFAULT NULL,
    ProducedAt        INTEGER         DEFAULT NULL,
    TypeId            TEXT            DEFAULT NULL,  -- object type in the work catalog (objecttypes.json); NULL for an object without a type
    OwnerId           TEXT            DEFAULT NULL,  -- owner (a character id); NULL when it belongs to nobody
    Condition         REAL    NOT NULL DEFAULT 1.0,  -- 1 new .. 0 worn out
    LentTo            TEXT            DEFAULT NULL,  -- the character the owner has lent it to; NULL when not lent
    LentAt            INTEGER         DEFAULT NULL,  -- WorldTicks of the loan (restarted when an overdue loan is reported)
    StoredAt          TEXT            DEFAULT NULL,  -- where a tool is kept when not in use; NULL for an object with no such place
    HeldBy            TEXT            DEFAULT NULL,
    ConsumedAt        INTEGER         DEFAULT NULL
);

-- ── Affordances ───────────────────────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS Affordances (
    ObjectId     TEXT NOT NULL REFERENCES WorldObjects(Id) ON DELETE CASCADE,
    Type         TEXT NOT NULL,
    Satisfaction REAL NOT NULL,
    PRIMARY KEY (ObjectId, Type)
);

-- ── Nutritional Profiles ──────────────────────────────────────────────────────
-- All gain columns are nullable: NULL means "use engine config default".

-- ObjectQuantities: only objects standing for more than one unit, or marked as a finite stock, have a row (absence = one ordinary unit).
CREATE TABLE IF NOT EXISTS ObjectQuantities (
    ObjectId TEXT    PRIMARY KEY REFERENCES WorldObjects(Id) ON DELETE CASCADE,
    Quantity INTEGER NOT NULL,
    Stock    INTEGER NOT NULL DEFAULT 0
);

-- FieldStates: the crop cycle of a field object (absence = not a farmed field).
CREATE TABLE IF NOT EXISTS FieldStates (
    ObjectId      TEXT    PRIMARY KEY REFERENCES WorldObjects(Id) ON DELETE CASCADE,
    Stage         TEXT    NOT NULL,
    AreaHectares  REAL    NOT NULL,
    SownAt        INTEGER DEFAULT NULL,
    RipeAt        INTEGER DEFAULT NULL,
    DegreeDays    REAL    NOT NULL DEFAULT 0.0,
    SeedUnits     INTEGER NOT NULL DEFAULT 0,
    YearFactor    REAL    NOT NULL DEFAULT 1.0,
    WorkDoneHours REAL    NOT NULL DEFAULT 0.0,
    PendingUnits  INTEGER NOT NULL DEFAULT 0,
    ThreshHoursRemaining REAL NOT NULL DEFAULT 0.0,
    ReapedYear    INTEGER DEFAULT NULL
);

CREATE TABLE IF NOT EXISTS NutritionalProfiles (
    ObjectId          TEXT PRIMARY KEY REFERENCES WorldObjects(Id) ON DELETE CASCADE,
    CalorieGain       REAL DEFAULT NULL,
    ProteinGain       REAL DEFAULT NULL,
    IronGain          REAL DEFAULT NULL,
    VitaminDGain      REAL DEFAULT NULL,
    HydrationGain     REAL DEFAULT NULL,
    HemeIronFraction  REAL DEFAULT NULL,
    VitaminCMilligrams REAL DEFAULT NULL,
    KcalPer100g       REAL DEFAULT NULL
);

-- ── Indexes ───────────────────────────────────────────────────────────────────

-- Hot path: GetObjectsAt — called every behavior tick.
-- Partial index: only indexes available objects (not held, not consumed).
CREATE INDEX IF NOT EXISTS idx_objects_location_available
    ON WorldObjects(LocationId)
    WHERE HeldBy IS NULL AND ConsumedAt IS NULL;

-- Foraging queries (ContingencySearchEngine): find locations with Food/Drink.
CREATE INDEX IF NOT EXISTS idx_objects_category_available
    ON WorldObjects(Category, IsAvailable)
    WHERE HeldBy IS NULL AND ConsumedAt IS NULL;

-- Inventory queries (GetHeldBy).
CREATE INDEX IF NOT EXISTS idx_objects_heldby
    ON WorldObjects(HeldBy)
    WHERE HeldBy IS NOT NULL;

-- Respawn scheduler: find consumed objects awaiting respawn.
CREATE INDEX IF NOT EXISTS idx_objects_consumed
    ON WorldObjects(ConsumedAt)
    WHERE ConsumedAt IS NOT NULL;

-- Batch affordance loading (EnrichWithAffordances).
CREATE INDEX IF NOT EXISTS idx_affordances_object
    ON Affordances(ObjectId);

-- Location type filter (WorldMap / FindLocationWithCategory).
CREATE INDEX IF NOT EXISTS idx_locations_type
    ON Locations(Type);

-- ── Schema version stamp ──────────────────────────────────────────────────────
-- Inserted once. Subsequent runs hit the OR IGNORE guard.

INSERT OR IGNORE INTO SchemaVersion (Version, AppliedAt)
VALUES (1, datetime('now'));
