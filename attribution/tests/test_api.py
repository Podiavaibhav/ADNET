import os

os.environ.setdefault("INTERNAL_SERVICE_TOKEN", "test-token")

from fastapi.testclient import TestClient

from app.main import app

client = TestClient(app)
HEADERS = {"X-Internal-Token": "test-token"}


def payload(touch_count: int, revenue: str = "100.00") -> dict:
    return {
        "conversions": [
            {
                "conversionId": "7f9c24e8-3b7a-4d1c-9a51-6a2f0e8c1b34",
                "revenue": revenue,
                "touches": [
                    {
                        "touchId": f"00000000-0000-0000-0000-00000000000{i}",
                        "campaignId": "22222222-2222-2222-2222-222222222222",
                        "occurredAt": "2026-11-20T10:00:00Z",
                    }
                    for i in range(touch_count)
                ],
            }
        ]
    }


def test_missing_token_is_rejected():
    assert client.post("/attribute", json=payload(1)).status_code == 401


def test_wrong_token_is_rejected():
    assert client.post(
        "/attribute", json=payload(1), headers={"X-Internal-Token": "nope"}
    ).status_code == 401


def test_three_models_returned_with_remainder_last():
    response = client.post("/attribute", json=payload(3), headers=HEADERS)
    assert response.status_code == 200
    credits = response.json()["results"][0]["credits"]
    linear = [c for c in credits if c["model"] == "linear"]
    assert [c["revenue"] for c in linear] == ["33.33", "33.33", "33.34"]
    assert len(credits) == 9


def test_conversion_without_touches_is_unattributed():
    response = client.post("/attribute", json=payload(0), headers=HEADERS)
    assert response.status_code == 200
    assert response.json()["results"] == []


def test_negative_revenue_is_rejected():
    response = client.post("/attribute", json=payload(1, "-1.00"), headers=HEADERS)
    assert response.status_code == 422


def test_correlation_id_is_echoed():
    response = client.post(
        "/attribute",
        json=payload(1),
        headers={**HEADERS, "X-Correlation-ID": "test-correlation-123"},
    )
    assert response.status_code == 200
    assert response.headers.get("X-Correlation-ID") == "test-correlation-123"
