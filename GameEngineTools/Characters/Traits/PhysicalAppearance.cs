// PhysicalAppearance.cs
// Copyright (c) 50PSoftware

namespace GameEngineTools.Characters.Traits
{
    using GameEngineTools.Characters.Core;
    using GameEngineTools.Characters.Engines.Physiology;

    /// <summary>
    /// Stable physical-appearance traits (genetics/morphology). The runtime "current look" is
    /// derived from this plus physiology via <see cref="AppearanceProjector"/>.
    /// </summary>
    /// <param name="Body">Body morphology (skeleton, soft tissue, proportions, posture).</param>
    /// <param name="Face">Facial morphology.</param>
    /// <param name="Surface">Skin/hair surface traits.</param>
    /// <param name="Colors">Pigmentation traits (skin, eyes, hair).</param>
    /// <param name="DistinctiveMarks">Optional distinctive marks (scars, tattoos, …).</param>
    /// <param name="HairLengthCm">Baseline hair length in cm.</param>
    public sealed record PhysicalAppearance(
        BodyMorphology Body,
        FacialMorphology Face,
        SurfaceTraits Surface,
        ColorTraits Colors,
        IReadOnlyList<string>? DistinctiveMarks = null,
        double HairLengthCm = 35.0)
    { }

    /// <summary>Overall body frame size.</summary>
    public enum BodyFrame
    {
        /// <summary>Petite frame.</summary>
        Petite,

        /// <summary>Medium frame.</summary>
        Medium,

        /// <summary>Large frame.</summary>
        Large,

        /// <summary>Strong/robust frame.</summary>
        Strong
    }

    /// <summary>Skin tone category.</summary>
    public enum SkinTone
    {
        /// <summary>Very fair.</summary>
        VeryFair,

        /// <summary>Fair.</summary>
        Fair,

        /// <summary>Light.</summary>
        Light,

        /// <summary>Light-medium.</summary>
        LightMedium,

        /// <summary>Medium.</summary>
        Medium,

        /// <summary>Tan.</summary>
        Tan,

        /// <summary>Dark.</summary>
        Dark,

        /// <summary>Very dark.</summary>
        VeryDark,

        /// <summary>Olive.</summary>
        Olive
    }

    /// <summary>Eye colour.</summary>
    public enum EyeColor
    {
        /// <summary>Brown.</summary>
        Brown,

        /// <summary>Hazel.</summary>
        Hazel,

        /// <summary>Green.</summary>
        Green,

        /// <summary>Blue.</summary>
        Blue,

        /// <summary>Gray.</summary>
        Gray,

        /// <summary>Amber.</summary>
        Amber
    }

    /// <summary>Natural hair colour.</summary>
    public enum HairColorNatural
    {
        /// <summary>Black.</summary>
        Black,

        /// <summary>Dark brown.</summary>
        DarkBrown,

        /// <summary>Brown.</summary>
        Brown,

        /// <summary>Auburn.</summary>
        Auburn,

        /// <summary>Red.</summary>
        Red,

        /// <summary>Blond.</summary>
        Blond,

        /// <summary>Dark blond.</summary>
        DarkBlond
    }

    /// <summary>Hair texture type.</summary>
    public enum HairType
    {
        /// <summary>Straight.</summary>
        Straight,

        /// <summary>Wavy.</summary>
        Wavy,

        /// <summary>Curly.</summary>
        Curly,

        /// <summary>Coily.</summary>
        Coily
    }

    /// <summary>Face shape.</summary>
    public enum FaceShape
    {
        /// <summary>Oval.</summary>
        Oval,

        /// <summary>Round.</summary>
        Round,

        /// <summary>Square.</summary>
        Square,

        /// <summary>Heart.</summary>
        Heart,

        /// <summary>Diamond.</summary>
        Diamond,

        /// <summary>Oblong.</summary>
        Oblong
    }

    /// <summary>
    /// Derived "current look" projection — the appearance a character presents this tick,
    /// computed from stable traits and the live physiological/aging state.
    /// </summary>
    /// <param name="WeightKg">Estimated body weight in kg.</param>
    /// <param name="Bmi">Estimated body-mass index.</param>
    /// <param name="BodyFatPct">Estimated body-fat percentage.</param>
    /// <param name="HairLengthCm">Current hair length in cm.</param>
    /// <param name="PostureScore">Posture/bearing quality, 0..100.</param>
    /// <param name="SkinOiliness">Skin oiliness, 0..100.</param>
    /// <param name="AcneLevel">Acne level, 0..100.</param>
    /// <param name="Bloating">Current bloating level.</param>
    public sealed record AppearanceView(
        double WeightKg,
        double Bmi,
        double BodyFatPct,
        double HairLengthCm,
        double PostureScore,       // 0..100
        double SkinOiliness,       // 0..100
        double AcneLevel,          // 0..100
        BloatingLevel Bloating,    // None/Light/Medium/High
        /// <summary>Fraction of grey hair (0..1); from PhysicalAgingState.GreyFraction.</summary>
        double GreyFraction = 0.0,
        /// <summary>Hair density/fullness (0..1); from PhysicalAgingState.HairDensity.</summary>
        double HairDensity = 1.0,
        /// <summary>Wrinkle score (0..100); from PhysicalAgingState.WrinkleScore.</summary>
        double WrinkleScore = 0.0,
        string? ClothingStyle = null,
        string? MakeupStyle = null,
        /// <summary>Mass of the pregnancy that is not fat at its stage in kg (see <see cref="GestationalBody"/>); already included in <c>WeightKg</c> and <c>Bmi</c>, the fat is in the reserve.</summary>
        double PregnancyMassKg = 0.0,
        /// <summary>Growth of the breast volume in ml over the pre-pregnancy volume (see <see cref="GestationalBody"/>).</summary>
        double BreastVolumeChangeMl = 0.0);

    /// <summary>Discrete water-retention / bloating level.</summary>
    public enum BloatingLevel
    {
        /// <summary>No bloating.</summary>
        None,

        /// <summary>Light bloating.</summary>
        Light,

        /// <summary>Medium bloating.</summary>
        Medium,

        /// <summary>High bloating.</summary>
        High
    }

    /// <summary>
    /// Pure projection from stable traits plus physiology to a derived <see cref="AppearanceView"/>.
    /// Stateless and side-effect-free.
    /// </summary>
    public static class AppearanceProjector
    {
        /// <summary>Age in years up to which the body-fat share is the child reference (pick).</summary>
        private const double ChildFatEndYears = 20.0;

        /// <summary>Years over which the child reference blends into the adult expression (pick).</summary>
        private const double ChildFatBlendYears = 1.0;

        /// <summary>
        /// Computes the current appearance from the trait and the physiology snapshot.
        /// Has no side effects; you can store the resulting <see cref="AppearanceView"/>.
        /// </summary>
        public static AppearanceView Compute(
            PhysicalAppearance trait,
            PhysiologyState physio,
            SexBiology biology,
            PhysicalAgingState? aging = null,
            double? growthBmi = null,
            double? exactAgeYears = null)
        {
            // Weight is outside the sim – it is expected you track it separately, or we approximate it from 2 indices:
            // Energy (long-term) and ImmuneLoad (short-term, worsens skin appearance).
            // Here we pick reasonable defaults; you can replace them with your own weight tracking.
            var bmiJitter = (50 - physio.Energy) * 0.003; // nízká energie → mírně horší BMI proxy
            var bmi = Math.Clamp(ConstitutionBmi(trait, biology) + bmiJitter, 16.0, 30.0);

            // A growing child with no energy reserve of its own has the WHO BMI for its age (see GrowthReference), not the adult estimate.
            if (growthBmi is { } growing)
            {
                bmi = growing;
            }

            var heightCm = trait.Body.Proportions.HeightCm;
            var weight = bmi * Math.Pow(heightCm / 100.0, 2);

            var ageYears = aging?.AgeYears ?? physio.Aging?.AgeYears ?? 30.0;
            var exactAge = exactAgeYears ?? ageYears;
            var adultBodyFat = Math.Clamp(
                BodyFatFor(bmi, ageYears, biology) * 0.45 + (8.0 + trait.Body.SoftTissue.Adiposity * 37.0) * 0.55,
                8,
                45);
            var bodyFat = adultBodyFat;

            // From 2 to 20 years the fat share is the Shypailo and Wong 2020 FMI of the child's BMI; the next year blends into the adult expression.
            if (exactAge >= Generation.BodyCompositionReference.MinAgeYears && exactAge < ChildFatEndYears + ChildFatBlendYears)
            {
                var fmiZ = (trait.Body.SoftTissue.Adiposity - 0.5) * 4.0; // pick: Adiposity 0..1 maps to -2..+2 SD
                var childBodyFat = 100.0 * Generation.BodyCompositionReference.FatFraction(biology, exactAge, bmi, fmiZ);
                var toAdult = Math.Clamp((exactAge - ChildFatEndYears) / ChildFatBlendYears, 0.0, 1.0);
                bodyFat = childBodyFat + (adultBodyFat - childBodyFat) * toAdult;
            }

            // Once the energy stores exist they are the body: weight, BMI and fat share follow them (a starved body looks starved).
            if (physio.EnergyReserve is { } reserve && heightCm > 0.0)
            {
                weight = EnergyMath.WeightKg(reserve);
                bmi = EnergyMath.Bmi(reserve, heightCm);
                bodyFat = 100.0 * reserve.FatKg / weight;
            }

            // A pregnant body also carries the mass of the pregnancy (it is not in the reserve); the fat share stays that of the reserve.
            var pregnancyMass = GestationalBody.PregnancyMassKg(physio.Pregnancy);
            if (pregnancyMass > 0.0 && heightCm > 0.0)
            {
                weight += pregnancyMass;
                bmi = weight / Math.Pow(heightCm / 100.0, 2);
            }

            // Skin appearance (very roughly): glands + inflammation ↔ ImmuneLoad, hormonal effects from the cycle via SymptomBloat.
            var oil = Math.Clamp(18 + physio.ImmuneLoad * 0.55 + (1.0 - trait.Surface.SkinThickness) * 12.0, 0, 100);
            var acne = Math.Clamp(
                8 + physio.ImmuneLoad * 0.65 + physio.BodyTempDelta * 5 + (1.0 - trait.Surface.SkinSmoothness) * 18.0,
                0,
                100);

            // Bloat – PMS/menses/luteal phase increases water retention
            var bloat = BloatingLevel.None;
            if (physio.Cycle is { } c)
            {
                bloat = c.Phase switch
                {
                    CyclePhase.Menses => BloatingLevel.Medium,
                    CyclePhase.Luteal => BloatingLevel.Light,
                    _ => BloatingLevel.None
                };
                // If the State already has a bloat symptom 0..100, remap it:
                if (c.SymptomBloat >= 66)
                {
                    bloat = BloatingLevel.High;
                }
                else if (c.SymptomBloat >= 33)
                {
                    bloat = BloatingLevel.Medium;
                }
            }

            // Posture and overall "look" quality decline with fatigue/pain
            var posture = Math.Clamp(
                trait.Body.Posture.PostureUprightness * 100.0 - physio.SleepDebtHours * 5 - physio.Pain * 0.4,
                0,
                100);

            // Hair: the runtime aging state overrides the static trait
            var hairLen = Math.Clamp(aging?.HairLengthCm ?? trait.HairLengthCm, 0.0, 120.0);
            var greyFrac = Math.Clamp(aging?.GreyFraction ?? 0.0, 0, 1);
            var hairDens = Math.Clamp(aging?.HairDensity ?? 1.0, 0, 1);
            var wrinkles = Math.Clamp(aging?.WrinkleScore ?? 0.0, 0, 100);

            return new AppearanceView(
                WeightKg: Round1(weight),
                Bmi: Math.Round(bmi, 1),
                BodyFatPct: Math.Round(bodyFat, 1),
                HairLengthCm: Round1(hairLen),
                PostureScore: Math.Round(posture, 1),
                SkinOiliness: Math.Round(oil, 1),
                AcneLevel: Math.Round(acne, 1),
                Bloating: bloat,
                GreyFraction: Math.Round(greyFrac, 3),
                HairDensity: Math.Round(hairDens, 3),
                WrinkleScore: Math.Round(wrinkles, 1),
                PregnancyMassKg: Math.Round(pregnancyMass, 2),
                BreastVolumeChangeMl: Math.Round(GestationalBody.BreastVolumeChangeMl(physio.Pregnancy, physio.Postpartum), 1)
            );
        }

        /// <summary>The BMI the body build points to before any reserve or energy effect: a mix of the sex and robustness baseline and the soft-tissue morphology.</summary>
        public static double ConstitutionBmi(PhysicalAppearance trait, SexBiology biology)
        {
            var baselineBmi = BaselineBmiFor(trait.Body, biology);
            var morphologyBmi = 18.5 + trait.Body.SoftTissue.Adiposity * 8.0 + trait.Body.SoftTissue.Muscularity * 2.2;
            return (baselineBmi * 0.35) + (morphologyBmi * 0.65);
        }

        private static double BaselineBmiFor(BodyMorphology body, SexBiology biology)
        {
            var mid = biology == SexBiology.Female ? 22.0 : 23.0;
            var robustnessShift = (body.Skeletal.SkeletalRobustness - 0.5) * 2.2;
            var adiposityShift = (body.SoftTissue.Adiposity - 0.5) * 1.5;
            return mid + robustnessShift + adiposityShift;
        }

        private static double BodyFatFor(double bmi, double ageYears, SexBiology biology)
        {
            // Deurenberg, Weststrate & Seidell 1991 (Br J Nutr 65:105-14, doi 10.1079/bjn19910073): adults and children (15 and younger) have separate formulas; sex = 1 for males. The child branch now serves only infants under 2 years (older children use BodyCompositionReference).
            var male = biology == SexBiology.Male ? 1.0 : 0.0;
            return ageYears <= 15.0
                ? 1.51 * bmi - 0.70 * ageYears - 3.6 * male + 1.4
                : 1.20 * bmi + 0.23 * ageYears - 10.8 * male - 5.4;
        }

        private static double Round1(double v) => Math.Round(v, 1);
    }
}
