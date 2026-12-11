terraform {
  required_version = ">= 1.5"

  required_providers {
    digitalocean = {
      source  = "digitalocean/digitalocean"
      version = "~> 2.40"
    }
  }
}

# Token-ul se da prin variabila de mediu TF_VAR_do_token (nu se scrie in fisiere si nu intra in Git)
provider "digitalocean" {
  token = var.do_token
}
