using Avalonia.Media;
using PetFam.Core.Pets;

namespace PetFam.Desktop.Rendering;

public enum EarKind { CatPointed, CatSmall, CatFolded, DogFloppy, DogLongFloppy, DogErect }

public enum TailKind { CatLong, CatPlume, DogCurl, DogPlume, DogPompom, DogStub, DogThin, DogFeather }

public enum FaceKind { Kitten, Flat, Button, Fox }

/// <summary>
/// The coat's shape, beyond its colour: a big neck ruff (Pomeranian, Husky), tight curls (Poodle, Bichon), long silky
/// hair falling to the floor (Maltese), a long-haired cat's ruff and britches (Persian, Maine Coon, Ragdoll), or a
/// retriever's feathering under the chest and belly.
/// </summary>
public enum CoatKind { Short, Fluffy, Curly, Silky, Long, Feathered }

/// <summary>
/// How a breed is drawn: coat colours (RGB hex), cel-shading tints, proportions relative to the species' base body,
/// and the parts that make the breed recognisable (ears, face, tail, coat pattern). HeadColor and EarColor are for a
/// head or ears in another colour than the body (a French Bulldog's grey head on a white body); Topknot is a tuft
/// of hair standing on the crown (Maltese, Shih Tzu).
/// </summary>
public sealed record BreedLook(
    uint Fur, uint Belly, uint Dark, uint Nose, uint EarInner, uint Paw, uint Saddle, uint Chest, uint Leg, uint Iris,
    (float R, float G, float B) Shade, (float R, float G, float B) StripeTint, uint Line,
    bool Stripes, EarKind Ears, TailKind Tail, FaceKind Face,
    float BodyLen = 1f, float BodyR = 1f, float Legs = 1f, float Head = 1f, float EarSize = 1f,
    uint? Point = null, bool Blaze = false, float HeadFluff = 0f,
    bool EarTufts = false, uint? TailTip = null, bool Hairless = false,
    float Size = 1f, float Snout = 1f, CoatKind Coat = CoatKind.Short, bool PaleSnout = true, bool Cap = false,
    bool Spots = false, float Cheeks = 1f, bool PointLegs = false,
    float MuzzleW = 1f, float MuzzleH = 1f, float Jowls = 0f, bool Brows = false, uint? MuzzleColor = null,
    float EyeSize = 1f, uint? Bow = null, uint? OddEye = null,
    uint? HeadColor = null, uint? EarColor = null, bool Topknot = false, bool FaceMask = false)
{
    public static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static readonly (float, float, float) Cool = (0.90f, 0.92f, 0.98f);
    private static readonly (float, float, float) Warm = (0.98f, 0.86f, 0.80f);
    /// <summary>The soft warm shadow on a cream-white coat.</summary>
    private static readonly (float, float, float) Cream = (0.95f, 0.89f, 0.85f);
    private static readonly (float, float, float) Plain = (1f, 1f, 1f);

    private static readonly Dictionary<string, BreedLook> Looks = new()
    {
        // ---------------------------------------------------------------- dogs
        // Colours, markings and faces follow the character sheets: warm cream whites, dark brown outlines, big dark eyes.
        ["pomeranian"] = new(0xF7A655, 0xFBE2BF, 0x5A3414, 0x2A1410, 0xF4B8A0, 0xFBE6CC, 0xF7A655, 0xFBE2BF, 0xF7A655, 0x2A1610,
            Warm, (0.88f, 0.66f, 0.46f), 0x6A3F22, Stripes: false, EarKind.DogErect, TailKind.DogCurl, FaceKind.Fox,
            Size: 0.85f, EarSize: 0.8f, HeadFluff: 0.8f, BodyR: 1.25f, Coat: CoatKind.Fluffy, Snout: 0.7f, MuzzleW: 0.8f, MuzzleH: 0.8f, Brows: true, EyeSize: 1.05f,
            TailTip: 0xFBE2BF),
        ["maltese"] = new(0xFBF5EC, 0xFFFBF4, 0x3A2A22, 0x2A1410, 0xF2DCD4, 0xFFFBF4, 0xFBF5EC, 0xFFFBF4, 0xFBF5EC, 0x2A1610,
            Cream, Plain, 0x5A3520, Stripes: false, EarKind.DogLongFloppy, TailKind.DogPlume, FaceKind.Button,
            BodyLen: 0.95f, Legs: 0.9f, HeadFluff: 0.3f,
            Size: 0.85f, Coat: CoatKind.Silky, Snout: 0.8f, MuzzleW: 0.85f, MuzzleH: 0.85f, EyeSize: 1.05f, Topknot: true),
        ["poodle"] = new(0xE6A066, 0xF2B581, 0x4A2412, 0x2A1410, 0xE0A070, 0xE6A066, 0xE09A60, 0xF6C898, 0xE6A066, 0x2A1610,
            Warm, Plain, 0x5A2C10, Stripes: false, EarKind.DogLongFloppy, TailKind.DogPompom, FaceKind.Button,
            BodyLen: 0.9f, Legs: 1.1f, HeadFluff: 0.7f,
            Size: 0.95f, Coat: CoatKind.Curly, Snout: 0.9f, MuzzleW: 0.75f, MuzzleH: 0.8f, Brows: true, EyeSize: 1.05f, EarColor: 0xD98C52),
        ["bichon"] = new(0xFBF5EC, 0xFFFBF4, 0x2E2824, 0x2A1410, 0xF0DCD0, 0xFFFBF4, 0xFBF5EC, 0xFFFBF4, 0xFBF5EC, 0x2A1610,
            Cream, Plain, 0x4A2F23, Stripes: false, EarKind.DogFloppy, TailKind.DogPompom, FaceKind.Button,
            Head: 1.05f, EarSize: 0.85f, HeadFluff: 1f,
            Size: 0.9f, Coat: CoatKind.Curly, Snout: 0.75f, MuzzleW: 0.9f, EyeSize: 1.05f),
        ["shiba"] = new(0xF2A152, 0xFBEFDD, 0x4E2A12, 0x2A1410, 0xF7C0B4, 0xFBEFDD, 0xF2A152, 0xFBEFDD, 0xF2A152, 0x2A1610,
            Warm, Plain, 0x4A2008, Stripes: false, EarKind.DogErect, TailKind.DogCurl, FaceKind.Fox,
            Coat: CoatKind.Fluffy, MuzzleW: 0.85f, MuzzleH: 0.8f, Brows: true, EyeSize: 1f, TailTip: 0xFBEFDD),
        ["corgi"] = new(0xF7A64F, 0xFBF6E8, 0x4E2A12, 0x2A1410, 0xF7C0B4, 0xFBF6E8, 0xF7A64F, 0xFBF6E8, 0xFBF6E8, 0x2A1610,
            Warm, Plain, 0x4A2008, Stripes: false, EarKind.DogErect, TailKind.DogStub, FaceKind.Fox,
            BodyLen: 1.3f, BodyR: 1.05f, Legs: 0.55f, EarSize: 1.35f, Blaze: true,
            Snout: 0.95f, MuzzleW: 0.85f, MuzzleH: 0.85f, EyeSize: 1f),
        ["golden-retriever"] = new(0xF8CF80, 0xFBE9C0, 0x5A3618, 0x2A1410, 0xF0C078, 0xFBE9C0, 0xF8CF80, 0xFBE9C0, 0xF8CF80, 0x2A1610,
            Warm, Plain, 0x5A3312, Stripes: false, EarKind.DogFloppy, TailKind.DogFeather, FaceKind.Fox,
            BodyLen: 1.15f, BodyR: 1.1f, Legs: 1.15f, Head: 1.05f, EarSize: 1.1f,
            Size: 1.35f, Snout: 1.1f, Coat: CoatKind.Feathered, MuzzleW: 1.15f, MuzzleH: 1.05f, Jowls: 0.25f, EyeSize: 1.08f, EarColor: 0xF4B860),
        ["french-bulldog"] = new(0xFBF2E8, 0xFBF2E8, 0x2A2220, 0x1E1A18, 0xF7B9B0, 0xFBF2E8, 0x62574F, 0xFBF2E8, 0xFBF2E8, 0x2A1610,
            Cream, Plain, 0x2E201A, Stripes: false, EarKind.DogErect, TailKind.DogStub, FaceKind.Flat,
            BodyLen: 0.9f, BodyR: 1.15f, Legs: 0.8f, Head: 1.1f, EarSize: 1.5f, Blaze: true,
            Size: 0.95f, Snout: 0.4f, MuzzleW: 1.4f, MuzzleH: 1.05f, Jowls: 0.55f, MuzzleColor: 0x8E7A70, EyeSize: 1.1f,
            HeadColor: 0x62574F, EarColor: 0x62574F),
        ["dachshund"] = new(0x6E4635, 0xF2A65A, 0x3A1C0E, 0x1A0A06, 0x8A5A44, 0xF2A65A, 0x6E4635, 0xF2A65A, 0x6E4635, 0x2A1610,
            Warm, Plain, 0x2D0F03, Stripes: false, EarKind.DogLongFloppy, TailKind.DogThin, FaceKind.Fox,
            BodyLen: 1.45f, Legs: 0.5f, Head: 0.95f,
            Snout: 1.2f, MuzzleW: 0.75f, MuzzleH: 0.78f, Brows: true, EyeSize: 1.05f, MuzzleColor: 0xF2A65A, EarColor: 0x62392A),
        ["siberian-husky"] = new(0x646266, 0xFBF6EE, 0x2A2A2E, 0x1E1A1C, 0xF7BDBC, 0xFBF6EE, 0x646266, 0xFBF6EE, 0xFBF6EE, 0x5AA8E8,
            Cool, Plain, 0x1E1A1C, Stripes: false, EarKind.DogErect, TailKind.DogCurl, FaceKind.Fox,
            BodyLen: 1.1f, Legs: 1.15f, EarSize: 1.1f, Blaze: true,
            Size: 1.3f, Snout: 1.05f, Coat: CoatKind.Fluffy, Cap: true, MuzzleW: 0.9f, MuzzleH: 0.85f, Brows: true, EyeSize: 1f,
            TailTip: 0xFBF6EE, FaceMask: true),
        ["chihuahua"] = new(0xF7C088, 0xFBEFD8, 0x4A3220, 0x2A1410, 0xF7B9A8, 0xFBEFD8, 0xF7C088, 0xFBEFD8, 0xF7C088, 0x2A1610,
            Warm, Plain, 0x5D3318, Stripes: false, EarKind.DogErect, TailKind.DogCurl, FaceKind.Button,
            BodyLen: 0.8f, BodyR: 0.85f, Legs: 0.95f, Head: 1.15f, EarSize: 1.6f, Blaze: true,
            Size: 0.72f, Snout: 0.65f, MuzzleW: 0.7f, MuzzleH: 0.7f, EyeSize: 1.15f, TailTip: 0xFBEFD8),
        ["beagle"] = new(0xE98F40, 0xFBF6EC, 0x3A2414, 0x2A1410, 0xE0A070, 0xFBF6EC, 0x4E3226, 0xFBF6EC, 0xFBF6EC, 0x2A1610,
            Warm, Plain, 0x3A1A0C, Stripes: false, EarKind.DogLongFloppy, TailKind.DogThin, FaceKind.Fox,
            BodyLen: 1.05f, Legs: 0.95f, Blaze: true, TailTip: 0xFBF6EC,
            Size: 1.05f, Snout: 1.05f, MuzzleW: 1.05f, Jowls: 0.3f, EyeSize: 1.05f, EarColor: 0xE98F40),
        ["jindo"] = new(0xFBF6EE, 0xFFFBF5, 0x4E3218, 0x2A1410, 0xF7BDBC, 0xFFFBF5, 0xFBF6EE, 0xFFFBF5, 0xFBF6EE, 0x2A1610,
            Cream, Plain, 0x3C1E10, Stripes: false, EarKind.DogErect, TailKind.DogCurl, FaceKind.Fox,
            BodyLen: 1.05f, Legs: 1.15f,
            Size: 1.15f, Snout: 1.05f, Coat: CoatKind.Fluffy, MuzzleW: 0.9f, MuzzleH: 0.85f, EyeSize: 1f),

        ["samoyed"] = new(0xFBF6EE, 0xFFFBF5, 0x2A2420, 0x1E1A18, 0xF7BDBC, 0xFFFBF5, 0xFBF6EE, 0xFFFBF5, 0xFBF6EE, 0x2A1610,
            Cream, Plain, 0x3C241A, Stripes: false, EarKind.DogErect, TailKind.DogCurl, FaceKind.Fox,
            BodyLen: 1.05f, BodyR: 1.15f, Legs: 1.05f, EarSize: 0.9f, HeadFluff: 0.6f,
            Size: 1.25f, Snout: 0.95f, Coat: CoatKind.Fluffy, MuzzleW: 0.9f, MuzzleH: 0.85f, EyeSize: 0.95f),
        ["border-collie"] = new(0x3E3636, 0xFBF6EE, 0x141010, 0x1A1414, 0x5A4A48, 0xFBF6EE, 0x3E3636, 0xFBF6EE, 0xFBF6EE, 0x3A2414,
            Cool, Plain, 0x1A1212, Stripes: false, EarKind.DogFloppy, TailKind.DogFeather, FaceKind.Fox,
            BodyLen: 1.1f, Legs: 1.1f, EarSize: 0.8f, Blaze: true, TailTip: 0xFBF6EE,
            Size: 1.15f, Snout: 1.05f, MuzzleW: 0.85f, MuzzleH: 0.85f, EyeSize: 1f, EarColor: 0x3E3636),
        ["shih-tzu"] = new(0xFBF6E8, 0xFBF6E8, 0x4A3220, 0x2A1410, 0xC89060, 0xFBF6E8, 0xD8A070, 0xFFFBF2, 0xFBF6E8, 0x2A1610,
            Cream, Plain, 0x4A2812, Stripes: false, EarKind.DogLongFloppy, TailKind.DogPlume, FaceKind.Flat,
            BodyLen: 0.95f, Legs: 0.8f, HeadFluff: 0.5f, Blaze: true,
            Size: 0.85f, Snout: 0.45f, Coat: CoatKind.Silky, MuzzleW: 1.1f, EyeSize: 1.1f, Topknot: true,
            HeadColor: 0xD8A070, EarColor: 0xA8744E, FaceMask: true),
        ["pug"] = new(0xF7D2A8, 0xFBE0C0, 0x2A2018, 0x141010, 0x6F5040, 0xF7D2A8, 0xF2C89A, 0xFBE0C0, 0xF7D2A8, 0x2A1610,
            Warm, Plain, 0x3D1E0E, Stripes: false, EarKind.DogFloppy, TailKind.DogCurl, FaceKind.Flat,
            BodyLen: 0.85f, BodyR: 1.15f, Legs: 0.8f, Head: 1.1f, EarSize: 0.95f,
            Size: 0.85f, Snout: 0.35f, MuzzleW: 1.3f, MuzzleH: 1.05f, Jowls: 0.5f, MuzzleColor: 0x6F5040, EyeSize: 1.2f, EarColor: 0x6F5040),

        // ---------------------------------------------------------------- cats
        ["korean-shorthair"] = new(0xA9AFB8, 0xF3F3F1, 0x3E434C, 0xE08E98, 0xF2B4B6, 0xF3F3F1, 0x747B87, 0xF5F5F3, 0xA9AFB8, 0x4E7A34,
            Cool, (0.58f, 0.60f, 0.66f), 0x454A55, Stripes: true, EarKind.CatPointed, TailKind.CatLong, FaceKind.Kitten),
        ["russian-blue"] = new(0x8C98A8, 0xA9B3C0, 0x3A414C, 0x6E7684, 0xB8A6B8, 0x9CA6B4, 0x808C9C, 0xA2ACBA, 0x8C98A8, 0x3FA34E,
            (0.90f, 0.93f, 1.0f), Plain, 0x3E4652, Stripes: false, EarKind.CatPointed, TailKind.CatLong, FaceKind.Kitten,
            BodyR: 0.92f, Legs: 1.1f, EarSize: 1.15f,
            Size: 0.95f, Snout: 1.05f),
        ["british-shorthair"] = new(0x7F8A99, 0x98A2B0, 0x383E48, 0x5E6672, 0xB0A0AE, 0x8C96A4, 0x77818F, 0x8E98A6, 0x7F8A99, 0xD9871C,
            Cool, Plain, 0x383E48, Stripes: false, EarKind.CatSmall, TailKind.CatLong, FaceKind.Kitten,
            BodyR: 1.15f, Legs: 0.9f, Head: 1.12f,
            Size: 1.1f, Cheeks: 1.35f, MuzzleW: 1.15f),
        ["scottish-fold"] = new(0xE9CBA0, 0xFFF8EE, 0x7A5232, 0xE9A0A0, 0xF0C0B0, 0xFFF8EE, 0xD9AE78, 0xFFF8EE, 0xE9CBA0, 0xD99A2B,
            Warm, (0.88f, 0.78f, 0.66f), 0x6E4A2E, Stripes: true, EarKind.CatFolded, TailKind.CatLong, FaceKind.Kitten,
            Head: 1.08f,
            Cheeks: 1.2f),
        ["persian"] = new(0xF4F1EC, 0xFFFFFF, 0x6A6460, 0xEAA2A8, 0xF4C4C8, 0xFAF8F4, 0xECE6DE, 0xFFFFFF, 0xF4F1EC, 0x4F86D6,
            (0.92f, 0.93f, 0.98f), Plain, 0x7A7470, Stripes: false, EarKind.CatSmall, TailKind.CatPlume, FaceKind.Flat,
            BodyR: 1.1f, Legs: 0.85f, HeadFluff: 0.35f,
            Size: 1.05f, Coat: CoatKind.Long, Cheeks: 1.2f),
        ["ragdoll"] = new(0xF1E9DA, 0xFFFDF8, 0x4E3A30, 0xD9A0A0, 0xE2B8B0, 0xFFFFFF, 0xE4D6C0, 0xFFFFFF, 0xF1E9DA, 0x4C8FE0,
            Warm, Plain, 0x5E4638, Stripes: false, EarKind.CatPointed, TailKind.CatPlume, FaceKind.Kitten,
            BodyLen: 1.1f, BodyR: 1.1f, Head: 1.05f, Point: 0x7A5A48,
            Size: 1.2f, Coat: CoatKind.Long, PointLegs: true),
        ["siamese"] = new(0xF2E6D2, 0xFBF5EA, 0x3A2A22, 0x6A4A42, 0xD8A8A0, 0x5A4034, 0xE6D6BC, 0xFBF5EA, 0xF2E6D2, 0x3E7FD8,
            Warm, Plain, 0x5A4034, Stripes: false, EarKind.CatPointed, TailKind.CatLong, FaceKind.Kitten,
            BodyR: 0.9f, Legs: 1.1f, EarSize: 1.25f, Point: 0x5A4034,
            Size: 0.95f, PointLegs: true, Snout: 1.3f, MuzzleW: 0.85f),
        ["maine-coon"] = new(0xB08454, 0xF2E6D6, 0x3E2A18, 0xC88078, 0xE8B8A0, 0xF2E6D6, 0x6E4A2C, 0xF4EADC, 0xB08454, 0xD9A23A,
            Warm, (0.62f, 0.5f, 0.4f), 0x4E3420, Stripes: true, EarKind.CatPointed, TailKind.CatPlume, FaceKind.Kitten,
            BodyLen: 1.2f, BodyR: 1.15f, Head: 1.1f, EarSize: 1.2f, HeadFluff: 0.3f, EarTufts: true,
            Size: 1.3f, Coat: CoatKind.Long, Snout: 1.1f, MuzzleW: 1.25f, MuzzleH: 1.15f),
        ["bengal"] = new(0xE2A85A, 0xF8E8C8, 0x3A2412, 0xC88070, 0xE8B090, 0xF6E4C4, 0x5A3A1E, 0xFAEED6, 0xE2A85A, 0x6DAA3A,
            Warm, (0.55f, 0.4f, 0.28f), 0x5A3418, Stripes: false, EarKind.CatPointed, TailKind.CatLong, FaceKind.Kitten,
            Legs: 1.1f, EarSize: 0.95f,
            Spots: true, Snout: 1.08f),
        ["sphynx"] = new(0xE8C2B0, 0xF2D2C4, 0x5A3A34, 0xD98A8A, 0xE9A9A0, 0xEECAB8, 0xDDB2A0, 0xF0CEC0, 0xE8C2B0, 0x4FA36A,
            Warm, Plain, 0x7A4E44, Stripes: false, EarKind.CatPointed, TailKind.CatLong, FaceKind.Kitten,
            BodyR: 0.9f, Legs: 1.05f, EarSize: 1.5f, Hairless: true,
            Size: 0.95f, Snout: 1.1f),
        ["abyssinian"] = new(0xC9874A, 0xE8C49A, 0x4A2A14, 0xC87870, 0xE0A890, 0xE6BC90, 0xA86A34, 0xEACCA4, 0xC9874A, 0xC9A030,
            Warm, Plain, 0x5A3418, Stripes: false, EarKind.CatPointed, TailKind.CatLong, FaceKind.Kitten,
            BodyR: 0.9f, Legs: 1.1f, EarSize: 1.3f, Snout: 1.12f),
        ["american-shorthair"] = new(0xB8BEC6, 0xF2F2F0, 0x2E3238, 0xD98A90, 0xF0B4B6, 0xF2F2F0, 0x3E434C, 0xF4F4F2, 0xB8BEC6, 0x5A9A3A,
            Cool, (0.42f, 0.44f, 0.5f), 0x3A3E46, Stripes: true, EarKind.CatPointed, TailKind.CatLong, FaceKind.Kitten,
            BodyR: 1.05f, Head: 1.05f, Cheeks: 1.1f),
        ["norwegian-forest"] = new(0x9A7A5A, 0xF0E8DC, 0x3A2A1C, 0xC88078, 0xE8B8A0, 0xF0E8DC, 0x5A4430, 0xF4ECE0, 0x9A7A5A, 0x6AAA4A,
            Warm, (0.6f, 0.5f, 0.42f), 0x4A3624, Stripes: true, EarKind.CatPointed, TailKind.CatPlume, FaceKind.Kitten,
            BodyLen: 1.15f, BodyR: 1.1f, EarSize: 1.1f, HeadFluff: 0.35f, EarTufts: true,
            Size: 1.25f, Coat: CoatKind.Long, Snout: 1.05f),
        ["turkish-angora"] = new(0xFAF8F4, 0xFFFFFF, 0x5A5450, 0xE8A0A8, 0xF4C4C8, 0xFFFFFF, 0xF0ECE6, 0xFFFFFF, 0xFAF8F4, 0x4F86D6,
            Cool, Plain, 0x8A847E, Stripes: false, EarKind.CatPointed, TailKind.CatPlume, FaceKind.Kitten,
            BodyR: 0.9f, Legs: 1.1f, EarSize: 1.2f,
            Size: 0.95f, Snout: 1.1f, OddEye: 0xD9A030),
        ["exotic-shorthair"] = new(0xE8A868, 0xFCEBD4, 0x6A3A1A, 0xE08A80, 0xF2BCA8, 0xFCEBD4, 0xC8783A, 0xFCEFDC, 0xE8A868, 0xD98A1C,
            Warm, (0.82f, 0.6f, 0.42f), 0x7A4420, Stripes: true, EarKind.CatSmall, TailKind.CatLong, FaceKind.Flat,
            BodyR: 1.15f, Legs: 0.85f, Head: 1.15f,
            Cheeks: 1.3f, MuzzleW: 1.1f),
        ["munchkin"] = new(0xF0B46A, 0xFFF4E2, 0x7A4A1E, 0xE8939A, 0xF4BCA8, 0xFFF4E2, 0xDB8A3E, 0xFFF6E8, 0xF0B46A, 0xD8A030,
            (0.98f, 0.88f, 0.82f), (0.85f, 0.66f, 0.48f), 0x7A4A20, Stripes: true, EarKind.CatPointed, TailKind.CatLong, FaceKind.Kitten,
            Legs: 0.55f,
            Size: 0.9f),
    };

    public static BreedLook Of(Pet pet) => Of(pet.Breed);

    public static BreedLook Of(Breed breed) =>
        Looks.TryGetValue(breed.Id, out var look) ? look : Looks[Breed.Default(breed.Species).Id];
}
