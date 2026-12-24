"""Dice core: d100 roll-under tests.

Rules (design/02-mechanics-spec.md):
  * Roll under the target. 01 = critical success, 100 (00) = critical failure.
  * Dramatic success: success by 10+ (target - roll >= 10).
  * Dramatic failure: failure by 10+ (roll - target >= 10).
All functions take an rng with a randint(a, b) method (random.Random works),
so tests can inject a deterministic stub.
"""
from dataclasses import dataclass


def roll_die(rng, sides: int) -> int:
    if sides < 2:
        raise ValueError("die must have at least 2 sides")
    return rng.randint(1, sides)


def roll_d100(rng) -> int:
    """Percentile roll: tens die 0-9, units die 1-10 -> 1..100."""
    return rng.randint(0, 9) * 10 + rng.randint(1, 10)


def characteristic_bonus(value: int) -> int:
    """Tens digit of a percentage characteristic: floor((value - 1) / 10)."""
    if value < 1:
        raise ValueError("characteristic must be >= 1")
    return (value - 1) // 10


@dataclass(frozen=True)
class TestResult:
    roll: int
    target: int
    success: bool
    critical_success: bool = False
    critical_failure: bool = False
    dramatic_success: bool = False
    dramatic_failure: bool = False
    @property
    def margin(self) -> int:
        return self.target - self.roll

    @property
    def degrees_of_success(self) -> int:
        """Whole tens by which a successful roll beat the target (0 on failure)."""
        return max(0, (self.target - self.roll) // 10) if self.success else 0

    @property
    def degrees_of_failure(self) -> int:
        """Whole tens by which a failed roll missed the target (0 on success)."""
        return max(0, (self.roll - self.target) // 10) if not self.success else 0


def resolve_test(roll: int, target: int) -> TestResult:
    if not 1 <= roll <= 100:
        raise ValueError("roll must be 1..100")
    critical_success = roll == 1
    critical_failure = roll == 100
    # 01 always succeeds and 100 always fails, even when the target is
    # <= 0 or >= 100.
    success = critical_success or ((not critical_failure) and roll <= target)
    return TestResult(
        roll=roll, target=target, success=success,
        critical_success=critical_success, critical_failure=critical_failure,
        dramatic_success=success and target - roll >= 10,
        dramatic_failure=(not success) and roll - target >= 10,
    )


def roll_test(rng, target: int) -> TestResult:
    return resolve_test(roll_d100(rng), target)


def roll_damage(rng, expression: str) -> int:
    """Roll a damage expression such as ``1d10+2`` or ``2d5``."""
    import re
    match = re.match(r"^(\d+)d(\d+)([+-]\d+)?$", expression.strip())
    if not match:
        raise ValueError(f"bad damage expression: {expression!r}")
    count, sides, mod = int(match.group(1)), int(match.group(2)), int(match.group(3) or 0)
    return sum(roll_die(rng, sides) for _ in range(count)) + mod
