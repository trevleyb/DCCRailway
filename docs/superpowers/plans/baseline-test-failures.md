# Baseline test failures (net11.0, 2026-12-07)

Final state after the connections-and-services work: no failures anywhere. `dotnet build DCCRailway.sln` has 0 errors.

- DCCRailway.Common.Test: 62 passed
- DCCRailway.Controller.Test: 30 passed, 19 skipped (hardware tests marked [Ignore], not failures)
- DCCRailway.Service.Test: 170 passed
- DCCRailway.Withrottle.Test: 4 passed
- DCCRailway.Test: no tests discovered (no NUnit3TestAdapter reference in that project)
