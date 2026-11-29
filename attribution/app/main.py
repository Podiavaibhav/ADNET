"""Internal attribution service.

Called only by the API with X-Internal-Token. No public port is published, and
the service never touches the database: it receives journeys and returns credits.
"""

from __future__ import annotations

import hmac
import json
import logging
import os
from decimal import Decimal, InvalidOperation

from fastapi import FastAPI, Header, HTTPException
from fastapi.responses import JSONResponse
from pydantic import BaseModel, ConfigDict, Field, field_validator
from pydantic.alias_generators import to_camel

from .engine import MODELS, allocate

app = FastAPI(title="AdPilot attribution", version="1.0", docs_url=None, redoc_url=None)

MAX_CONVERSIONS = 1000
MAX_TOUCHES = 200


class CamelModel(BaseModel):
    """The API speaks camelCase; Python stays snake_case internally."""

    model_config = ConfigDict(alias_generator=to_camel, populate_by_name=True)


class Touch(CamelModel):
    touch_id: str
    campaign_id: str
    occurred_at: str


class Conversion(CamelModel):
    conversion_id: str
    revenue: Decimal
    touches: list[Touch] = Field(default_factory=list)

    @field_validator("revenue")
    @classmethod
    def revenue_is_money(cls, value: Decimal) -> Decimal:
        if value < 0:
            raise ValueError("revenue cannot be negative")
        if value != value.quantize(Decimal("0.01")):
            raise ValueError("revenue allows at most two decimals")
        return value


class AttributeRequest(CamelModel):
    conversions: list[Conversion] = Field(default_factory=list)


class Credit(CamelModel):
    model: str
    touch_id: str
    campaign_id: str
    fraction: str
    revenue: str


class ConversionResult(CamelModel):
    conversion_id: str
    credits: list[Credit]


class AttributeResponse(CamelModel):
    results: list[ConversionResult]


logger = logging.getLogger("adpilot-attribution")

def _token() -> str:
    value = os.environ.get("INTERNAL_SERVICE_TOKEN", "")
    if not value:
        raise RuntimeError("INTERNAL_SERVICE_TOKEN is not configured")
    return value


@app.get("/health/live")
def live() -> dict[str, str]:
    return {"status": "ok"}


@app.post("/attribute", response_model=AttributeResponse)
def attribute(
    request: AttributeRequest,
    x_internal_token: str | None = Header(default=None),
    x_correlation_id: str | None = Header(default=None),
) -> AttributeResponse:
    if not x_internal_token or not hmac.compare_digest(x_internal_token, _token()):
        raise HTTPException(status_code=401, detail="invalid internal token")
    if len(request.conversions) > MAX_CONVERSIONS:
        raise HTTPException(status_code=422, detail=f"at most {MAX_CONVERSIONS} conversions per batch")

    results: list[ConversionResult] = []
    total_conversions = 0
    total_revenue = Decimal("0")
    try:
        for conversion in request.conversions:
            if len(conversion.touches) > MAX_TOUCHES:
                raise HTTPException(status_code=422, detail=f"at most {MAX_TOUCHES} touches per conversion")
            if not conversion.touches:
                continue

            total_conversions += 1
            total_revenue += conversion.revenue
            cents = int((conversion.revenue * 100).to_integral_value())
            credits = [
                Credit(
                    model=model,
                    touch_id=conversion.touches[split.touch_index].touch_id,
                    campaign_id=conversion.touches[split.touch_index].campaign_id,
                    fraction=f"{split.fraction:.6f}",
                    revenue=f"{split.revenue:.2f}",
                )
                for model in MODELS
                for split in allocate(model, cents, len(conversion.touches))
            ]
            results.append(ConversionResult(conversion_id=conversion.conversion_id, credits=credits))
    except (InvalidOperation, ValueError) as error:
        raise HTTPException(status_code=422, detail=str(error)) from error

    # Log structured JSON entry
    log_entry = {
        "service": "adpilot-attribution",
        "correlationId": x_correlation_id or "unknown",
        "conversions": total_conversions,
        "revenue": str(total_revenue),
        "outcome": "success",
    }
    logger.info(json.dumps(log_entry))

    # Create response with correlation ID header
    response = JSONResponse(content=AttributeResponse(results=results).model_dump())
    if x_correlation_id:
        response.headers["X-Correlation-ID"] = x_correlation_id
    return response
