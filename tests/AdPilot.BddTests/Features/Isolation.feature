Feature: Tenant isolation
  AdPilot is multi-tenant. Each agency sees only its own data.

  Scenario: Another tenant's campaign is hidden
    Given a manager from agency A
    And a campaign owned by agency B
    When the manager requests that campaign
    Then the response status is 404

  Scenario: A viewer cannot create a campaign
    Given an advertiser viewer
    When the viewer submits a valid campaign
    Then the response status is 403
