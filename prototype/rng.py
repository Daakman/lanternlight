"""Shared 32-bit LCG, FNV-1a, and high-bit inclusive range mapping."""

MULTIPLIER = 1664525
INCREMENT = 1013904223
MODULUS_MASK = 0xFFFFFFFF
FNV_OFFSET = 2166136261
FNV_PRIME = 16777619


def next(state: int) -> int:
    return (MULTIPLIER * (int(state) & MODULUS_MASK) + INCREMENT) & MODULUS_MASK


def fnv1a32(text: str) -> int:
    value = FNV_OFFSET
    for char in str(text):
        value ^= ord(char)
        value = (value * FNV_PRIME) & MODULUS_MASK
    return value


def range_inclusive(state: int, lo: int, hi: int) -> int:
    span = hi - lo + 1
    return lo + (((int(state) & MODULUS_MASK) * span) >> 32)


lcg_next = next
