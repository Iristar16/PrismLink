// Clash Verge Rev | 全局扩展脚本 / Global extension script
// When merging with another script, call addPrismLinkDirect(config)
// before returning the final config. Keep only one main function.
function main(config, profileName) {
  return addPrismLinkDirect(config);
}

function addPrismLinkDirect(config) {
  // Only PrismLink's LAN and private VPN ranges. Do not resolve domain names.
  const ranges = ["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "100.64.0.0/10"];
  const network = "OR,(" + ranges.map(cidr => "(IP-CIDR," + cidr + ",no-resolve)").join(",") + ")";
  const ports = {
    TCP: [47984, 47989, 48010, 48012],
    UDP: [47998, 47999, 48000, 48002, 48010]
  };
  const direct = Object.keys(ports).map(protocol => {
    const targets = ports[protocol].map(port => "(DST-PORT," + port + ")").join(",");
    return "AND,((NETWORK," + protocol + "),(OR,(" + targets + ")),(" + network + ")),DIRECT";
  });
  const existing = config.rules || [];
  config.rules = direct.concat(existing.filter(rule => !direct.includes(rule)));
  return config;
}
