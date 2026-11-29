#!/usr/bin/env python3
"""
AdPilot event simulator.

Generates synthetic impressions, clicks, and conversions and posts them to
the AdPilot ingestion endpoint with an API key.

Usage:
    python simulate.py \
        --url http://localhost:8080/api/v1/ingest/events \
        --api-key $API_KEY \
        --advertiser-id $ADVERTISER_ID \
        --campaign-ids $CAMPAIGN_ID1,$CAMPAIGN_ID2 \
        --count 100 \
        --batch-size 50
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import sys
import time
import uuid
from datetime import datetime, timezone, timedelta
from typing import Any

try:
    import requests
except ImportError:
    print("Error: requests module required. Install with: pip install requests")
    sys.exit(1)


def generate_event(
    event_type: str,
    advertiser_id: uuid.UUID,
    campaign_ids: list[uuid.UUID] | None,
    index: int,
) -> dict[str, Any]:
    """Generate a single synthetic event."""
    event_id = uuid.uuid4()
    now = datetime.now(timezone.utc)
    # Spread events over the last hour
    occurred_at = now - timedelta(minutes=index % 60)

    user_ref = f"demo-user-{index % 100:03d}"

    if event_type == "conversion":
        # Conversions have revenue
        revenue = round(10.0 + (index % 10) * 5.0, 2)
        return {
            "eventId": str(event_id),
            "type": event_type,
            "advertiserId": str(advertiser_id),
            "userRef": user_ref,
            "revenue": revenue,
            "occurredAt": occurred_at.isoformat(),
        }
    else:
        # Impressions and clicks need campaignId
        campaign_id = campaign_ids[index % len(campaign_ids)]
        return {
            "eventId": str(event_id),
            "type": event_type,
            "advertiserId": str(advertiser_id),
            "campaignId": str(campaign_id),
            "userRef": user_ref,
            "occurredAt": occurred_at.isoformat(),
        }


def generate_batch(
    advertiser_id: uuid.UUID,
    campaign_ids: list[uuid.UUID],
    count: int,
    batch_index: int,
) -> list[dict[str, Any]]:
    """Generate a batch of mixed events."""
    events = []
    batch_start = batch_index * count

    for i in range(count):
        idx = batch_start + i
        # Mix: 60% impressions, 30% clicks, 10% conversions
        r = idx % 10
        if r < 6:
            event_type = "impression"
        elif r < 9:
            event_type = "click"
        else:
            event_type = "conversion"

        events.append(
            generate_event(event_type, advertiser_id, campaign_ids, idx)
        )

    return events


def post_batch(
    url: str,
    api_key: str,
    batch: list[dict[str, Any]],
    correlation_id: str | None = None,
) -> dict[str, Any]:
    """Post a batch to the ingestion endpoint."""
    headers = {
        "X-Api-Key": api_key,
        "Content-Type": "application/json",
    }

    if correlation_id:
        headers["X-Correlation-ID"] = correlation_id

    payload = {"events": batch}

    try:
        response = requests.post(url, json=payload, headers=headers, timeout=30)
        return {
            "status_code": response.status_code,
            "correlation_id": response.headers.get("X-Correlation-ID", correlation_id or "unknown"),
            "body": response.text[:500] if response.status_code != 202 else None,
        }
    except requests.RequestException as e:
        return {
            "status_code": 0,
            "error": str(e),
            "correlation_id": correlation_id or "unknown",
        }


def main() -> int:
    parser = argparse.ArgumentParser(
        description="AdPilot event simulator",
        formatter_class=argparse.RawDescriptionHelpFormatter,
    )
    parser.add_argument("--url", required=True, help="Ingestion endpoint URL")
    parser.add_argument("--api-key", required=True, help="API key for authentication")
    parser.add_argument("--advertiser-id", required=True, help="Advertiser UUID")
    parser.add_argument(
        "--campaign-ids",
        required=True,
        help="Comma-separated list of campaign UUIDs",
    )
    parser.add_argument("--count", type=int, default=100, help="Total events to generate")
    parser.add_argument(
        "--batch-size",
        type=int,
        default=50,
        help="Events per batch (max 500)",
    )
    parser.add_argument(
        "--correlation-id",
        default=None,
        help="Optional correlation ID for tracing",
    )
    parser.add_argument(
        "--delay",
        type=float,
        default=0.1,
        help="Delay between batches in seconds",
    )

    args = parser.parse_args()

    try:
        advertiser_id = uuid.UUID(args.advertiser_id)
    except ValueError:
        print(f"Error: invalid advertiser-id: {args.advertiser_id}")
        return 1

    try:
        campaign_ids = [
            uuid.UUID(c.strip()) for c in args.campaign_ids.split(",") if c.strip()
        ]
    except ValueError as e:
        print(f"Error: invalid campaign-id: {e}")
        return 1

    if not campaign_ids:
        print("Error: at least one campaign-id is required")
        return 1

    if args.count < 1:
        print("Error: count must be at least 1")
        return 1

    if args.batch_size < 1 or args.batch_size > 500:
        print("Error: batch-size must be between 1 and 500")
        return 1

    print(f"Simulating {args.count} events for advertiser {advertiser_id}")
    print(f"Campaigns: {', '.join(str(c) for c in campaign_ids)}")
    print(f"Batch size: {args.batch_size}, URL: {args.url}")
    print("-" * 60)

    batches = []
    remaining = args.count
    batch_idx = 0

    while remaining > 0:
        batch_count = min(args.batch_size, remaining)
        batch = generate_batch(advertiser_id, campaign_ids, batch_count, batch_idx)
        batches.append(batch)
        remaining -= batch_count
        batch_idx += 1

    results = []
    for i, batch in enumerate(batches):
        correlation_id = args.correlation_id or f"sim-{int(time.time())}-{i}"
        result = post_batch(args.url, args.api_key, batch, correlation_id)
        results.append(result)

        status = result.get("status_code", "ERROR")
        corr = result.get("correlation_id", "unknown")
        print(f"Batch {i + 1}/{len(batches)}: HTTP {status} | Correlation-ID: {corr}")

        if status != 202:
            print(f"  Response: {result.get('body', result.get('error', 'unknown'))}")

        if i < len(batches) - 1:
            time.sleep(args.delay)

    # Summary
    print("-" * 60)
    accepted = sum(1 for r in results if r.get("status_code") == 202)
    failed = len(results) - accepted

    print(f"Total batches: {len(results)}")
    print(f"Accepted (202): {accepted}")
    print(f"Failed: {failed}")

    if failed > 0:
        print("\nFailed batches:")
        for i, r in enumerate(results):
            if r.get("status_code") != 202:
                print(f"  Batch {i + 1}: HTTP {r.get('status_code')} - {r.get('error', r.get('body', 'unknown'))}")

    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
