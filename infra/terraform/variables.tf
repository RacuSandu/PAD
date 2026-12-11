variable "do_token" {
  description = "Token API DigitalOcean (Control Panel -> API -> Generate New Token, cu drepturi de citire si scriere)."
  type        = string
  sensitive   = true
}

variable "github_owner" {
  description = "Utilizatorul/organizatia GitHub care detine repozitoriul, cu litere MICI (numele imaginilor Docker din ghcr.io)."
  type        = string
}

variable "project_name" {
  description = "Prefix pentru numele resurselor din cloud."
  type        = string
  default     = "pad-lab3"
}

variable "region" {
  description = "Regiunea DigitalOcean (fra1 = Frankfurt, ams3 = Amsterdam, ...)."
  type        = string
  default     = "fra1"
}

variable "ssh_public_key_path" {
  description = "Calea catre cheia SSH publica, adaugata pe masinile virtuale."
  type        = string
  default     = "~/.ssh/id_ed25519.pub"
}

variable "ssh_allowed_cidrs" {
  description = "Adresele care au voie sa se conecteze prin SSH la masina 'edge'. Pipeline-ul CD (GitHub Actions) are adrese variabile, deci implicit e deschis; autentificarea se face doar cu cheie SSH."
  type        = list(string)
  default     = ["0.0.0.0/0", "::/0"]
}

# ----------------------------------------------------------------------------- masini virtuale

variable "dw_count" {
  description = "Cate noduri data-warehouse (fiecare pe masina ei, cu baza ei de date)."
  type        = number
  default     = 2
}

variable "edge_size" {
  description = "Tipul masinii 'edge' (reverse proxy + Consul)."
  type        = string
  default     = "s-1vcpu-2gb"
}

variable "dw_size" {
  description = "Tipul masinilor DW (ruleaza DW + Cassandra, deci minim 4 GB RAM)."
  type        = string
  default     = "s-2vcpu-4gb"
}

# ----------------------------------------------------------------------------- imagini Docker

variable "image_tag" {
  description = "Eticheta imaginilor Docker pornite la crearea masinilor (CD-ul o actualizeaza ulterior)."
  type        = string
  default     = "latest"
}

variable "ghcr_user" {
  description = "Optional: utilizator GitHub pentru a descarca imagini PRIVATE din ghcr.io la prima pornire. Gol daca imaginile sunt publice."
  type        = string
  default     = ""
}

variable "ghcr_token" {
  description = "Optional: token GitHub (Personal Access Token cu read:packages) pentru imagini private."
  type        = string
  default     = ""
  sensitive   = true
}

# ----------------------------------------------------------------------------- cache (serviciu gestionat)

variable "use_managed_cache" {
  description = "true = Redis/Valkey GESTIONAT de DigitalOcean (serviciu cloud care inlocuieste Redis-ul nostru); false = Redis intr-un container pe masina 'edge'."
  type        = bool
  default     = true
}

variable "cache_engine" {
  description = "Motorul serviciului gestionat: 'valkey' (compatibil Redis) sau 'redis' daca DigitalOcean il mai permite."
  type        = string
  default     = "valkey"
}

variable "cache_version" {
  description = "Versiunea motorului gestionat (vezi 'doctl databases options versions' sau documentatia DigitalOcean)."
  type        = string
  default     = "8"
}

variable "cache_size" {
  description = "Tipul clusterului gestionat."
  type        = string
  default     = "db-s-1vcpu-1gb"
}

variable "cache_node_count" {
  description = "1 = un singur nod; 2 = cu nod de rezerva (standby) pentru backup."
  type        = number
  default     = 1
}

variable "cache_ttl_seconds" {
  description = "Cat timp raman raspunsurile in cache-ul proxy-ului."
  type        = number
  default     = 30
}
