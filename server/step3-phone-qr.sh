pip install -q --target ~/qrlib qrcode 2>/dev/null
az vm run-command invoke -g vpn-rg -n vpn-server --command-id RunShellScript \
  --scripts "cat /etc/wireguard/phone.conf" --query "value[0].message" -o tsv \
  | sed -n '/^\[Interface\]/,/^PersistentKeepalive/p' > ~/phone.conf
clear
PYTHONPATH=~/qrlib python3 -c "
import os,qrcode
q=qrcode.QRCode(border=2,error_correction=1)
q.add_data(open(os.path.expanduser('~/phone.conf')).read())
q.print_ascii(invert=True)"
rm -f ~/phone.conf
