Feature: Spend idempotency
  Spend requests use an Idempotency-Key header. Repeated requests with the same key count once.

  Scenario: A retried spend request counts once
    Given an active campaign with a budget of 1000
    When spend of 100 is sent twice with the same key
    Then the campaign spend is 100
