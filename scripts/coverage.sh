#!/bin/sh
# F-33: backend coverage report (ReportGenerator) and the coverage gate.
#   sh scripts/coverage.sh            run all backend tests with coverlet, then report and gate
#   sh scripts/coverage.sh --no-test  report and gate on the Cobertura files already in TestResults/ (CI)
# Writes coverage-report/ (HTML: open coverage-report/index.html, plus Summary.txt,
# SummaryGithub.md and Summary.json). Fails if Booking.Domain or Booking.Application is
# below MIN_LINE_COVERAGE (default 80, the target in technical-environment.md section 5).
# Needs `dotnet tool restore`; the full test run needs Docker (Testcontainers). On Windows use Git Bash.
set -eu

cd "$(dirname "$0")/.."
results=TestResults
report=coverage-report
min=${MIN_LINE_COVERAGE:-80}
case "$min" in
  '' | *[!0-9.]*) echo "::error::MIN_LINE_COVERAGE must be a number, got '$min'." >&2; exit 2 ;;
esac

if [ "${1:-}" != "--no-test" ]; then
  rm -rf "$results"
  dotnet test -c Release --collect "XPlat Code Coverage" --results-directory "$results"
fi

if ! find "$results" -name coverage.cobertura.xml 2>/dev/null | grep -q .; then
  echo "::error::No coverage.cobertura.xml under $results/. Run the tests with --collect \"XPlat Code Coverage\"." >&2
  exit 1
fi

# Excluded from the numbers: EF Core migrations and the design-time DbContext factories (generated or
# only used by `dotnet ef`; migrations run in every integration test anyway), the Kiota-generated client
# and source-generated files under obj/ (e.g. LoggerMessage).
rm -rf "$report"
dotnet reportgenerator \
  "-reports:$results/**/coverage.cobertura.xml" \
  "-targetdir:$report" \
  "-reporttypes:Html;TextSummary;MarkdownSummaryGithub;JsonSummary" \
  "-classfilters:-Booking.Infrastructure.Persistence.Migrations.*;-Booking.Infrastructure.Persistence.DesignTimeDbContextFactory;-Notification.Worker.Infrastructure.Persistence.Migrations.*;-Notification.Worker.Infrastructure.Persistence.DesignTimeDbContextFactory;-Notification.Worker.Infrastructure.Contacts.Generated.*;-Pricing.Api.Infrastructure.Persistence.Migrations.*;-Pricing.Api.Infrastructure.Persistence.DesignTimeDbContextFactory;-Pricing.Api.Infrastructure.Inventory.Generated.*;-Booking.Infrastructure.Pricing.Generated.*;-Analytics.Api.Infrastructure.Persistence.Migrations.*;-Analytics.Api.Infrastructure.Persistence.DesignTimeDbContextFactory;-Analytics.Api.Infrastructure.Inventory.Generated.*;-Loyalty.Api.Infrastructure.Persistence.Migrations.*;-Loyalty.Api.Infrastructure.Persistence.DesignTimeDbContextFactory" \
  "-filefilters:-*/obj/*" \
  "-title:Booking platform services" \
  "-verbosity:Warning"

cat "$report/Summary.txt"
# On GitHub Actions, put the summary on the run page before the gate can fail the step.
if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
  cat "$report/SummaryGithub.md" >> "$GITHUB_STEP_SUMMARY"
fi

# Gate: the domain and application layers carry the business rules (ADR 0003, ADR 0018).
failed=0
for assembly in Booking.Domain Booking.Application; do
  line=$(jq -r --arg a "$assembly" '.coverage.assemblies[] | select(.name == $a) | .coverage' "$report/Summary.json")
  if [ -z "$line" ] || [ "$line" = "null" ]; then
    echo "::error::$assembly is missing from the coverage report." >&2
    failed=1
  elif awk -v l="$line" -v m="$min" 'BEGIN { exit !(l < m) }'; then
    echo "::error::$assembly line coverage is $line %, below the $min % target." >&2
    failed=1
  else
    echo "$assembly line coverage $line % (target >= $min %): ok"
  fi
done
exit "$failed"
