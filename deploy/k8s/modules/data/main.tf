# F-47 unit `data` (ADR 0020, deployment.md 10.5): generates every password at apply time (never committed, kept only
# in the encrypted state), writes one Secret per workload with the same variable names as compose, then installs the
# hotel-data chart (postgres always; redis, rabbitmq and mailpit with profile full).
variable "kubeconfig_path" {
  type = string
}

variable "cluster_name" {
  type = string
}

variable "repo_root" {
  type = string
}

variable "profile" {
  type = string
  validation {
    condition     = contains(["core", "full"], var.profile)
    error_message = "profile must be core or full."
  }
}

variable "images" {
  type        = map(string)
  description = "Third-party images (versions.hcl), the same pins as compose.yaml."
}

provider "kubernetes" {
  config_path    = var.kubeconfig_path
  config_context = "kind-${var.cluster_name}"
}

provider "helm" {
  kubernetes = {
    config_path    = var.kubeconfig_path
    config_context = "kind-${var.cluster_name}"
  }
}

locals {
  full     = var.profile == "full"
  apps_ns  = "hotel"
  data_ns  = "hotel-data"
  db_names = ["postgres", "booking_migrator", "booking_app", "notification_migrator", "notification_app", "pricing_migrator", "pricing_app", "analytics_migrator", "analytics_app", "loyalty_migrator", "loyalty_app"]
  mq_users = ["admin", "booking", "notification", "pricing", "analytics", "loyalty"]

  db = { for name in local.db_names : name => random_password.db[name].result }
  mq = { for name in local.mq_users : name => random_password.rabbitmq[name].result }
  client = {
    notification = random_password.client["notification"].result
    pricing      = random_password.client["pricing"].result
    analytics    = random_password.client["analytics"].result
  }

  # Connection strings: the compose strings, with the generated password (alphanumeric, so no escaping is needed).
  # The pool caps keep two pods (rolling update surge) under each role's CONNECTION LIMIT, as in compose.
  conn = {
    booking      = "Host=db;Port=5432;Database=booking;Username=booking_app;Password=${local.db.booking_app};Maximum Pool Size=20;GSS Encryption Mode=Disable"
    notification = "Host=db;Port=5432;Database=notification;Username=notification_app;Password=${local.db.notification_app};Maximum Pool Size=8;GSS Encryption Mode=Disable"
    pricing      = "Host=db;Port=5432;Database=pricing;Username=pricing_app;Password=${local.db.pricing_app};Maximum Pool Size=8;GSS Encryption Mode=Disable"
    analytics    = "Host=db;Port=5432;Database=analytics;Username=analytics_app;Password=${local.db.analytics_app};Maximum Pool Size=8;GSS Encryption Mode=Disable"
    loyalty      = "Host=db;Port=5432;Database=loyalty;Username=loyalty_app;Password=${local.db.loyalty_app};Maximum Pool Size=8;GSS Encryption Mode=Disable"
    # compose: ${REDIS_HOST:+...}, so empty unless the cache is on (profile full).
    redis = local.full ? "redis:6379,user=booking,password=${random_password.redis.result}" : ""
  }

  secrets = {
    # --- hotel-data ---
    "${local.data_ns}/postgres-env" = {
      POSTGRES_USER                  = "postgres"
      POSTGRES_PASSWORD              = local.db.postgres
      POSTGRES_DB                    = "postgres"
      BOOKING_MIGRATOR_PASSWORD      = local.db.booking_migrator
      BOOKING_DB_PASSWORD            = local.db.booking_app
      NOTIFICATION_MIGRATOR_PASSWORD = local.db.notification_migrator
      NOTIFICATION_DB_PASSWORD       = local.db.notification_app
      PRICING_MIGRATOR_PASSWORD      = local.db.pricing_migrator
      PRICING_DB_PASSWORD            = local.db.pricing_app
      ANALYTICS_MIGRATOR_PASSWORD    = local.db.analytics_migrator
      ANALYTICS_DB_PASSWORD          = local.db.analytics_app
      LOYALTY_MIGRATOR_PASSWORD      = local.db.loyalty_migrator
      LOYALTY_DB_PASSWORD            = local.db.loyalty_app
    }
    "${local.data_ns}/redis-env" = {
      REDIS_PASSWORD = random_password.redis.result
      REDISCLI_AUTH  = random_password.redis.result
    }
    "${local.data_ns}/rabbitmq-env" = {
      RABBITMQ_ADMIN_PASSWORD        = local.mq.admin
      RABBITMQ_BOOKING_PASSWORD      = local.mq.booking
      RABBITMQ_NOTIFICATION_PASSWORD = local.mq.notification
      RABBITMQ_PRICING_PASSWORD      = local.mq.pricing
      RABBITMQ_ANALYTICS_PASSWORD    = local.mq.analytics
      RABBITMQ_LOYALTY_PASSWORD      = local.mq.loyalty
    }
    # --- hotel: one Secret per workload, only what that workload reads ---
    "${local.apps_ns}/migrate-env"              = { PGPASSWORD = local.db.booking_migrator }
    "${local.apps_ns}/notification-migrate-env" = { PGPASSWORD = local.db.notification_migrator }
    "${local.apps_ns}/pricing-migrate-env"      = { PGPASSWORD = local.db.pricing_migrator }
    "${local.apps_ns}/analytics-migrate-env"    = { PGPASSWORD = local.db.analytics_migrator }
    "${local.apps_ns}/loyalty-migrate-env"      = { PGPASSWORD = local.db.loyalty_migrator }
    "${local.apps_ns}/booking-api-env" = {
      ConnectionStrings__BookingDb                     = local.conn.booking
      ConnectionStrings__Redis                         = local.conn.redis
      RabbitMq__Password                               = local.mq.booking
      ServiceAuth__Clients__notification__SecretSha256 = sha256(local.client.notification)
      ServiceAuth__Clients__pricing__SecretSha256      = sha256(local.client.pricing)
      ServiceAuth__Clients__analytics__SecretSha256    = sha256(local.client.analytics)
    }
    "${local.apps_ns}/notification-worker-env" = {
      ConnectionStrings__NotificationDb = local.conn.notification
      RabbitMq__Password                = local.mq.notification
      BookingApi__ClientSecret          = local.client.notification
    }
    "${local.apps_ns}/pricing-api-env" = {
      ConnectionStrings__PricingDb = local.conn.pricing
      RabbitMq__Password           = local.mq.pricing
      BookingApi__ClientSecret     = local.client.pricing
    }
    "${local.apps_ns}/analytics-api-env" = {
      ConnectionStrings__AnalyticsDb = local.conn.analytics
      RabbitMq__Password             = local.mq.analytics
      BookingApi__ClientSecret       = local.client.analytics
    }
    "${local.apps_ns}/loyalty-api-env" = {
      ConnectionStrings__LoyaltyDb = local.conn.loyalty
      RabbitMq__Password           = local.mq.loyalty
    }
  }
}

# Alphanumeric only: the values go into connection strings, a redis ACL rule and JSON without escaping.
resource "random_password" "db" {
  for_each = toset(local.db_names)
  length   = 32
  special  = false
}

resource "random_password" "rabbitmq" {
  for_each = toset(local.mq_users)
  length   = 32
  special  = false
}

resource "random_password" "redis" {
  length  = 32
  special = false
}

# Service-client secrets of /internal/* (ADR 0014 section 6): booking-api gets only their SHA-256.
resource "random_password" "client" {
  for_each = toset(["notification", "pricing", "analytics"])
  length   = 40
  special  = false
}

resource "kubernetes_secret_v1" "env" {
  # Keys only: the names are not secret, the values are (a for_each over secret values is refused).
  for_each = toset([for key, _ in local.secrets : key])

  metadata {
    namespace = split("/", each.key)[0]
    name      = split("/", each.key)[1]
    labels = {
      "app.kubernetes.io/part-of"    = "grand-hotel"
      "app.kubernetes.io/managed-by" = "opentofu"
    }
  }

  type = "Opaque"
  data = local.secrets[each.key]
}

resource "helm_release" "data" {
  name      = "hotel-data"
  namespace = local.data_ns
  chart     = "${var.repo_root}/deploy/k8s/charts/hotel-data"
  atomic    = true
  wait      = true
  timeout   = 600

  values = [yamlencode({
    images   = var.images
    redis    = { enabled = local.full }
    rabbitmq = { enabled = local.full }
    mailpit  = { enabled = local.full }
    # The same files compose mounts, read from the repository at apply time (no copy in the chart). CRLF is
    # stripped so a Windows checkout without the .gitattributes rule still yields valid shell scripts.
    postgres = {
      initScripts = { for f in fileset("${var.repo_root}/db/init", "*.sh") : f => replace(file("${var.repo_root}/db/init/${f}"), "\r\n", "\n") }
    }
    rabbitmqFiles = {
      "start.sh"      = replace(file("${var.repo_root}/deploy/rabbitmq/start.sh"), "\r\n", "\n")
      "rabbitmq.conf" = replace(file("${var.repo_root}/deploy/rabbitmq/rabbitmq.conf"), "\r\n", "\n")
    }
  })]

  depends_on = [kubernetes_secret_v1.env]
}
