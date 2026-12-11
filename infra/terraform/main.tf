# Infrastructura sistemului pe DigitalOcean (Infrastructure as Code).
#
#   Internet --80--> [edge: Smart Proxy + Consul] --retea privata (VPC)--> [dw1: DW + Cassandra] [dw2: DW + Cassandra] ...
#                              |
#                              +--> Redis/Valkey GESTIONAT (serviciu cloud) in aceeasi retea privata
#
# Tot ce e aici se creeaza cu "terraform apply" si se sterge cu "terraform destroy".

locals {
  ssh_public_key = trimspace(file(pathexpand(var.ssh_public_key_path)))

  # Sirul de conectare la Redis pentru proxy: serviciul gestionat (TLS, port privat) sau Redis-ul din container
  redis_connection = var.use_managed_cache ? join(",", [
    "${digitalocean_database_cluster.cache[0].private_host}:${digitalocean_database_cluster.cache[0].port}",
    "password=${digitalocean_database_cluster.cache[0].password}",
    "ssl=true",
    "abortConnect=false"
  ]) : "redis:6379,abortConnect=false"
}

# ------------------------------------------------------------------------- acces SSH, retea privata

resource "digitalocean_ssh_key" "deploy" {
  name       = "${var.project_name}-key"
  public_key = local.ssh_public_key
}

resource "digitalocean_vpc" "main" {
  name     = "${var.project_name}-vpc"
  region   = var.region
  ip_range = "10.20.0.0/24"
}

# ------------------------------------------------------------------------- serviciu cloud gestionat: cache

resource "digitalocean_database_cluster" "cache" {
  count                = var.use_managed_cache ? 1 : 0
  name                 = "${var.project_name}-cache"
  engine               = var.cache_engine
  version              = var.cache_version
  size                 = var.cache_size
  region               = var.region
  node_count           = var.cache_node_count
  private_network_uuid = digitalocean_vpc.main.id
}

# Doar masina "edge" (proxy-ul) are voie sa se conecteze la cache
resource "digitalocean_database_firewall" "cache" {
  count      = var.use_managed_cache ? 1 : 0
  cluster_id = digitalocean_database_cluster.cache[0].id

  rule {
    type  = "droplet"
    value = digitalocean_droplet.edge.id
  }
}

# ------------------------------------------------------------------------- masina "edge": reverse proxy + Consul

resource "digitalocean_droplet" "edge" {
  name     = "${var.project_name}-edge"
  image    = "ubuntu-24-04-x64"
  size     = var.edge_size
  region   = var.region
  vpc_uuid = digitalocean_vpc.main.id
  ssh_keys = [digitalocean_ssh_key.deploy.fingerprint]
  tags     = [var.project_name, "edge"]

  # Configurarea automata a masinii (instaleaza Docker, copiaza docker-compose.yml si porneste serviciile)
  user_data = templatefile("${path.module}/cloud-init/edge.yaml.tftpl", {
    compose_b64      = base64encode(file("${path.module}/../../deploy/edge/docker-compose.yml"))
    image_owner      = var.github_owner
    image_tag        = var.image_tag
    redis_connection = local.redis_connection
    redis_skip_cert  = var.use_managed_cache ? "true" : "false"
    cache_ttl        = var.cache_ttl_seconds
    compose_profiles = var.use_managed_cache ? "" : "local-redis"
    ghcr_user        = var.ghcr_user
    ghcr_token       = var.ghcr_token
  })
}

# ------------------------------------------------------------------------- masinile DW: nod DW + baza lui proprie

resource "digitalocean_droplet" "dw" {
  count    = var.dw_count
  name     = "${var.project_name}-dw${count.index + 1}"
  image    = "ubuntu-24-04-x64"
  size     = var.dw_size
  region   = var.region
  vpc_uuid = digitalocean_vpc.main.id
  ssh_keys = [digitalocean_ssh_key.deploy.fingerprint]
  tags     = [var.project_name, "dw"]

  user_data = templatefile("${path.module}/cloud-init/dw.yaml.tftpl", {
    compose_b64    = base64encode(file("${path.module}/../../deploy/dw/docker-compose.yml"))
    node_name      = "dw${count.index + 1}"
    image_owner    = var.github_owner
    image_tag      = var.image_tag
    consul_address = "http://${digitalocean_droplet.edge.ipv4_address_private}:8500"
    ghcr_user      = var.ghcr_user
    ghcr_token     = var.ghcr_token
  })
}

# ------------------------------------------------------------------------- firewall

resource "digitalocean_firewall" "edge" {
  name        = "${var.project_name}-edge"
  droplet_ids = [digitalocean_droplet.edge.id]

  inbound_rule {
    protocol         = "tcp"
    port_range       = "22"
    source_addresses = var.ssh_allowed_cidrs
  }

  # Singura poarta publica a sistemului: reverse proxy-ul pe portul 80
  inbound_rule {
    protocol         = "tcp"
    port_range       = "80"
    source_addresses = ["0.0.0.0/0", "::/0"]
  }

  # Consul: doar din reteaua privata (DW-urile se inregistreaza aici)
  inbound_rule {
    protocol         = "tcp"
    port_range       = "8500"
    source_addresses = [digitalocean_vpc.main.ip_range]
  }

  outbound_rule {
    protocol              = "tcp"
    port_range            = "1-65535"
    destination_addresses = ["0.0.0.0/0", "::/0"]
  }

  outbound_rule {
    protocol              = "udp"
    port_range            = "1-65535"
    destination_addresses = ["0.0.0.0/0", "::/0"]
  }

  outbound_rule {
    protocol              = "icmp"
    destination_addresses = ["0.0.0.0/0", "::/0"]
  }
}

resource "digitalocean_firewall" "dw" {
  name        = "${var.project_name}-dw"
  droplet_ids = digitalocean_droplet.dw[*].id

  # SSH doar din reteaua privata (se intra prin masina "edge")
  inbound_rule {
    protocol         = "tcp"
    port_range       = "22"
    source_addresses = [digitalocean_vpc.main.ip_range]
  }

  # DW-ul raspunde doar proxy-ului si lui Consul (din reteaua privata)
  inbound_rule {
    protocol         = "tcp"
    port_range       = "8080"
    source_addresses = [digitalocean_vpc.main.ip_range]
  }

  outbound_rule {
    protocol              = "tcp"
    port_range            = "1-65535"
    destination_addresses = ["0.0.0.0/0", "::/0"]
  }

  outbound_rule {
    protocol              = "udp"
    port_range            = "1-65535"
    destination_addresses = ["0.0.0.0/0", "::/0"]
  }

  outbound_rule {
    protocol              = "icmp"
    destination_addresses = ["0.0.0.0/0", "::/0"]
  }
}
