from read_range import wavelength, dbm_to_watt, db_to_linear, forward_link, return_link, read_range, dbm_til_w, RFIDReader, RFIDTag
import numpy as np

def beregn_system(P_tx_dBm, G_tx_dBi, P_sens_dBm, tag, f=865.7e6, p=1.0):
    lam = wavelength(f)
    P_tx, G_tx = dbm_to_watt(P_tx_dBm), db_to_linear(G_tx_dBi)
    P_sens = dbm_to_watt(P_sens_dBm)
    eirp = P_tx * G_tx * p          # p = polarisationseffektivitet
    r_rev = return_link(lam, P_tx, G_tx, tag.G_tag, tag.K * p**2, P_sens)
    r_fwd    = forward_link(lam, tag.G_tag, tag.tau, tag.P_th,    eirp=eirp)
    r_fwd_sr = forward_link(lam, tag.G_tag, tag.tau, tag.P_th_sr, eirp=eirp)
    return r_fwd, r_rev, min(r_fwd, r_rev), r_fwd_sr, min(r_fwd_sr, r_rev)

def krav_eirp(r, G_tx_dBi, P_sens_dBm, P_chip_dBm=-25.5, f=865.7e6,
              G_tag_dBi=-2.55, tau=0.9, K_dB=-8):
    """Mindste EIRP (dBm) og P_tx (dBm) for at læse et tag på afstanden r (m)."""
    lam = wavelength(f)
    L = 20 * np.log10(4 * np.pi * r / lam)          # fritrumstab (dB)
    tau_dB = 10 * np.log10(tau)
    eirp_fwd = P_chip_dBm + L - G_tag_dBi - tau_dB
    eirp_ret = P_sens_dBm + 2*L - 2*G_tag_dBi - K_dB - G_tx_dBi
    eirp = max(eirp_fwd, eirp_ret)
    return L, eirp_fwd, eirp_ret, eirp, eirp - G_tx_dBi

tag = RFIDTag(G_tag=db_to_linear(-2.55), P_th=dbm_to_watt(-25.5),
              P_th_sr=dbm_to_watt(-5.5), tau=0.9, K=db_to_linear(-8))

antenner = {
    "Laird S8658WPL (8,5 dBiC) (6 dBiL)":     6.,
    "KATHREIN Wide Range (15 dBi)": 15.0,
}

systemer = {
    "AAU (R200)":         (25,   5,   -75),
    "Lyngsoe 2 W ERP":    (26.5, 6., -93),
    "Lyngsoe 4 W ERP":    (29.5, 6., -93),
    "Lyngsoe 8 W ERP":    (26.5 + 10*np.log10(4), 6., -93),
    "Lyngsoe_100m_42,703":   (42.703, 6., -93),
    "Lyngsoe_100m_50,49":   (50.49, 6., -93),
    "beontag_setter_100m": (33.703, 15, -93),
    "lyngsoe_kathrein": (33, 15, -93),
}

def print_resultat(navn, r_fwd, r_rev, r_max, r_fwd_sr, r_max_sr):
    print(f"\n{navn}:")
    print(f"Forward link distance: {r_fwd:.2f} m")
    print(f"Return link distance: {r_rev:.2f} m")
    print(f"Maximum read range: {r_max:.2f} m\n")
    print(f"Short-range forward link distance: {r_fwd_sr:.2f} m")
    print(f"Short-range return link distance: {r_rev:.2f} m")
    print(f"Short-range maximum read range: {r_max_sr:.2f} m")

def print_tabel():
    print(f"\n{'System':<20}{'Forward':>10}{'Return':>10}{'Maks':>10}{'SR fwd':>10}{'SR maks':>10}")
    print("-" * 70)
    for navn, (ptx, gtx, psens) in systemer.items():
        r = beregn_system(ptx, gtx, psens, tag)
        print(f"{navn:<20}" + "".join(f"{x:>9.2f}m" for x in r))

def main():
    for navn, (ptx, gtx, psens) in systemer.items():
        print_resultat(navn, *beregn_system(ptx, gtx, psens, tag))
    print_tabel()
    r = 100           # m
    P_sens = -93      # dBm, Impinj R700

    for tilstand, P_chip in [("Normal", -25.5), ("Short Range", -5.5)]:
        print(f"\n=== {tilstand} (P_chip = {P_chip} dBm), r = {r} m ===")
        for navn, G_tx in antenner.items():
            L, e_fwd, e_ret, eirp, P_tx = krav_eirp(r, G_tx, P_sens, P_chip_dBm=P_chip)
            print(f"\n{navn}:")
            print(f"Fritrumstab L:          {L:.2f} dB")
            print(f"EIRP krævet (forward):  {e_fwd:.2f} dBm")
            print(f"EIRP krævet (return):   {e_ret:.2f} dBm")
            print(f"Nødvendig EIRP:         {eirp:.2f} dBm ({dbm_til_w(eirp):.1f} W)")
            print(f"Nødvendig P_tx:         {P_tx:.2f} dBm ({dbm_til_w(P_tx):.2f} W)")
            print(f"Begrænsende link:       {'forward' if e_fwd >= e_ret else 'return'}")

if __name__ == "__main__":
    main()
