#!/bin/bash
# Creates the Kingshot server on Oracle Cloud's Always Free tier. Run it once in OCI Cloud Shell:
#   bash launch.sh '<ssh public key>'
# It makes (or reuses) a network named "kingshot" and an Ampere A1 instance (2 OCPU, 12 GB, Ubuntu 24.04 arm64),
# retrying every availability domain while the region reports "Out of host capacity". It prints the public IP.
# Everything else (Docker, MySQL, the app, cloudflared, backups) is installed by the deploy job in GitHub Actions.
set -euo pipefail
PUBKEY="${1:?usage: bash launch.sh '<ssh public key>'}"
NAME=kingshot
C="${OCI_TENANCY:-$(oci os ns get-metadata | jq -r '.data."default-s3-compartment-id"')}"
first() { jq -r '.data[0].id // empty'; } # first id of an oci list (prints nothing when the list is empty)

VCN=$(oci network vcn list -c "$C" --display-name "$NAME" --all | first)
if [ -z "$VCN" ]; then
  echo "creating the network"
  VCN=$(oci network vcn create -c "$C" --display-name "$NAME" --cidr-blocks '["10.0.0.0/16"]' --dns-label kingshot \
    --wait-for-state AVAILABLE | jq -r .data.id)
fi
IGW=$(oci network internet-gateway list -c "$C" --vcn-id "$VCN" --all | first)
if [ -z "$IGW" ]; then
  IGW=$(oci network internet-gateway create -c "$C" --vcn-id "$VCN" --display-name "$NAME" --is-enabled true \
    --wait-for-state AVAILABLE | jq -r .data.id)
fi
RT=$(oci network vcn get --vcn-id "$VCN" | jq -r '.data."default-route-table-id"')
oci network route-table update --rt-id "$RT" --force \
  --route-rules "[{\"destination\":\"0.0.0.0/0\",\"destinationType\":\"CIDR_BLOCK\",\"networkEntityId\":\"$IGW\"}]" >/dev/null
SUBNET=$(oci network subnet list -c "$C" --vcn-id "$VCN" --all | first)
if [ -z "$SUBNET" ]; then
  # The VCN's default security list allows SSH (22) in and everything out, which is all the server needs.
  SUBNET=$(oci network subnet create -c "$C" --vcn-id "$VCN" --display-name "$NAME" --cidr-block 10.0.0.0/24 \
    --dns-label app --wait-for-state AVAILABLE | jq -r .data.id)
fi

INSTANCE=$(oci compute instance list -c "$C" --display-name "$NAME" --all \
  | jq -r '[.data[] | select(."lifecycle-state" != "TERMINATED" and ."lifecycle-state" != "TERMINATING")][0].id // empty')
if [ -z "$INSTANCE" ]; then
  IMAGE=$(oci compute image list -c "$C" --operating-system "Canonical Ubuntu" --operating-system-version "24.04" \
    --shape VM.Standard.A1.Flex --sort-by TIMECREATED --sort-order DESC --all | first)
  mapfile -t ADS < <(oci iam availability-domain list -c "$C" | jq -r '.data[].name')
  for attempt in $(seq 1 15); do
    for AD in "${ADS[@]}"; do
      echo "attempt $attempt: launching in $AD"
      if out=$(oci compute instance launch -c "$C" --availability-domain "$AD" --display-name "$NAME" \
        --shape VM.Standard.A1.Flex --shape-config '{"ocpus":2,"memoryInGBs":12}' --image-id "$IMAGE" \
        --subnet-id "$SUBNET" --assign-public-ip true --boot-volume-size-in-gbs 100 \
        --metadata "{\"ssh_authorized_keys\":\"$PUBKEY\"}" --wait-for-state RUNNING 2>&1); then
        INSTANCE=$(printf '%s' "$out" | sed -n '/^{/,$p' | jq -r .data.id)
        break 2
      fi
      case "$out" in
        *"Out of host capacity"* | *"OutOfCapacity"*) echo "  no free capacity there right now" ;;
        *) echo "$out"; exit 1 ;;
      esac
    done
    echo "waiting a minute before trying again"; sleep 60
  done
  [ -n "$INSTANCE" ] || { echo "Oracle has no free Arm capacity in this region right now. Run the same command again later."; exit 1; }
fi

IP=$(oci compute instance list-vnics --instance-id "$INSTANCE" | jq -r '.data[0]."public-ip"')
echo
echo "READY. Server public IP: $IP"
