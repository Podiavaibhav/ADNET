from decimal import Decimal

import pytest

from app.engine import allocate


def test_no_touch_returns_no_split():
    assert allocate("linear", 10000, 0) == []


def test_one_click_takes_everything():
    for model in ("first-touch", "last-touch", "linear"):
        splits = allocate(model, 10000, 1)
        assert [s.revenue for s in splits] == [Decimal("100.00")]
        assert splits[0].fraction == Decimal("1")


def test_first_touch_and_last_touch():
    first = allocate("first-touch", 10000, 3)
    assert [s.revenue for s in first] == [Decimal("100.00"), Decimal("0.00"), Decimal("0.00")]
    last = allocate("last-touch", 10000, 3)
    assert [s.revenue for s in last] == [Decimal("0.00"), Decimal("0.00"), Decimal("100.00")]


def test_rupee_100_three_way_split_puts_remainder_last():
    splits = allocate("linear", 10000, 3)
    assert [s.revenue for s in splits] == [Decimal("33.33"), Decimal("33.33"), Decimal("33.34")]
    assert sum(s.revenue for s in splits) == Decimal("100.00")


def test_linear_fractions_use_six_decimals():
    splits = allocate("linear", 10000, 3)
    assert [f"{s.fraction:.6f}" for s in splits] == ["0.333333", "0.333333", "0.333334"]
    assert sum(s.fraction for s in splits) == Decimal("1.000000")


def test_repeat_clicks_on_one_campaign_still_split_evenly():
    splits = allocate("linear", 10000, 3)
    assert len(splits) == 3
    assert all(abs(s.fraction - Decimal("0.333333")) < Decimal("0.000002") for s in splits[:2])


def test_unknown_model_is_rejected():
    with pytest.raises(ValueError):
        allocate("time-decay", 10000, 2)
