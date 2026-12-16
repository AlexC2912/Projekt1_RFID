import PySimpleGUI as sg
from datetime import datetime
from epc_counter import load_epc_data, locate


headings = ["ID", "EPC", "rum", "Sidst set", "Aktiviteter"]


def aktivitet(hours):
    """
    Returnerer aktivitetsniveauet baseret på 
    antallet af timer siden et tag blev læst.

    I funktionen er der et input hvilket er hours, som tages fra 
    funktionen build_rows
    """
    if hours <= 0.5:
        return "Meget Høj"
    elif hours <= 1.5:
        return "Høj"
    elif hours <= 2.5:
        return "Middel"
    elif hours <= 3.5:
        return "Lav"
    else:
        return "Meget lav"

def slet_maaling(hours):
    """
    Funktionen returner True hvis målingerne er over 24 timer gamle, med henblik på at slette dem fra listen,
    grundet at det ikke fylder listen med gamle målinger
    """
    if hours > 24:
        return True


def build_rows(epc_data):
    """
    Funktionen bygger rækkerne der bruges i GUI'en.
    Først oprettes en tom liste, der derefter fyldes med data.
    For-løkken gennemgår hver gang et ID_count går op, og henter dens epc_id og readers.
    De målinger bliver derefter numereret og tilføjet til listen rows.
    I loopet gennemgås hvornår målingerne blev taget, og slet gennemgås ud fra forrige funktion.
    Hvis slet returnerer True, fjernes målingen fra listen.
    Visse funktioner såsom locate og load_epc_data er importeret fra filen epc_counter.py.
    """
    rows = []
    
    for ID_count, (epc_id, readers) in enumerate(epc_data.items(), start=1):
        room_name, last_seen = locate(epc_id, readers)

        time_found = datetime.fromisoformat(str(last_seen))
        hours = (datetime.now() - time_found).total_seconds() / 3600
        slet = slet_maaling(hours)
        rows.append([
            ID_count,
            epc_id,
            room_name,
            time_found.strftime("%H:%M:%S"),
            aktivitet(hours),
        ])

        
        
        if slet:
            rows.remove([
                ID_count,
                epc_id,
                room_name,
                time_found.strftime("%H:%M:%S"),
                aktivitet(hours),
            ])

    return rows


layout = [
    [sg.Push(), sg.Text("", key="-CLOCK-")],
    [
        sg.Table(
            values=build_rows(load_epc_data()),
            headings=headings,
            key="-TABLE-",
            auto_size_columns=True,
            justification="left",
            num_rows=10,
        )
    ],
]

window = sg.Window("Oversigt", layout)

while True:
    event, values = window.read(timeout=1000)

    if event == sg.WIN_CLOSED:
        break

    window["-CLOCK-"].update(datetime.now().strftime("%H:%M:%S"))
    window["-TABLE-"].update(values=build_rows(load_epc_data()))

window.close()