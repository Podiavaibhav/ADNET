"""Attribution splits for the three models.

Mirrors AdPilot.Domain.AttributionMath: fractions use six decimals, money uses
two, and the last touch always takes the remainder so the parts add up.
"""

from __future__ import annotations

from dataclasses import dataclass
from decimal import Decimal, ROUND_DOWN

FRACTION_STEP = Decimal("0.000001")
MONEY_STEP = Decimal("0.01")
MODELS = ("first-touch", "last-touch", "linear")


@dataclass(frozen=True)
class Split:
    touch_index: int
    fraction: Decimal
    revenue: Decimal


def allocate(model: str, revenue_cents: int, touch_count: int) -> list[Split]:
    if touch_count <= 0:
        return []
    if model not in MODELS:
        raise ValueError(f"unknown attribution model: {model}")

    fractions = [Decimal(0)] * touch_count
    if model == "first-touch":
        fractions[0] = Decimal(1)
    elif model == "last-touch":
        fractions[-1] = Decimal(1)
    else:
        each = (Decimal(1) / Decimal(touch_count)).quantize(FRACTION_STEP, rounding=ROUND_DOWN)
        fractions = [each] * touch_count
        fractions[-1] += Decimal(1) - (each * touch_count)

    splits: list[Split] = []
    assigned = 0
    for index, fraction in enumerate(fractions):
        if index == touch_count - 1:
            revenue_cents_part = revenue_cents - assigned
        else:
            revenue_cents_part = int(
                (fraction * revenue_cents).quantize(MONEY_STEP, rounding=ROUND_DOWN)
            )
            assigned += revenue_cents_part
        splits.append(
            Split(
                touch_index=index,
                fraction=fraction,
                revenue=(Decimal(revenue_cents_part) / Decimal(100)).quantize(MONEY_STEP),
            )
        )
    return splits
