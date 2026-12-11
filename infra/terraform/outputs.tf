output "app_url" {
  description = "Adresa publica a sistemului (reverse proxy)."
  value       = "http://${digitalocean_droplet.edge.ipv4_address}"
}

output "edge_public_ip" {
  description = "IP-ul public al masinii edge -> secretul GitHub EDGE_HOST."
  value       = digitalocean_droplet.edge.ipv4_address
}

output "dw_private_ips" {
  description = "IP-urile private ale nodurilor DW, separate prin spatiu -> secretul GitHub DW_PRIVATE_IPS."
  value       = join(" ", digitalocean_droplet.dw[*].ipv4_address_private)
}

output "ssh_edge" {
  description = "Conectare SSH la masina edge."
  value       = "ssh root@${digitalocean_droplet.edge.ipv4_address}"
}

output "ssh_dw_via_edge" {
  description = "Conectare SSH la nodurile DW (prin masina edge, ca bastion)."
  value       = [for ip in digitalocean_droplet.dw[*].ipv4_address_private : "ssh -J root@${digitalocean_droplet.edge.ipv4_address} root@${ip}"]
}

output "consul_ui_tunnel" {
  description = "Tunel SSH pentru interfata Consul; apoi deschide http://localhost:8500"
  value       = "ssh -L 8500:localhost:8500 root@${digitalocean_droplet.edge.ipv4_address}"
}

output "managed_cache_private_host" {
  description = "Adresa privata a serviciului cache gestionat."
  value       = var.use_managed_cache ? digitalocean_database_cluster.cache[0].private_host : "(Redis in container pe edge)"
}
