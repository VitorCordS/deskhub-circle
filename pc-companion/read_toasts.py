import json
import os
import shutil
import sqlite3
import sys
import tempfile
import xml.etree.ElementTree as ET


def extract_texts(payload_bytes):
    if not payload_bytes:
        return []
    try:
        xml_str = payload_bytes.decode("utf-8", errors="ignore") if isinstance(payload_bytes, bytes) else str(payload_bytes)
        root = ET.fromstring(xml_str)
        texts = []
        for elem in root.iter():
            tag = elem.tag.split("}")[-1].lower()
            if tag == "text" and elem.text:
                cleaned = " ".join(elem.text.split()).strip()
                if cleaned:
                    texts.append(cleaned)
        return texts
    except Exception:
        return []


def main():
    since_time = int(sys.argv[1]) if len(sys.argv) > 1 else 0
    src = os.path.expandvars(r"%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db")
    if not os.path.exists(src):
        print("[]")
        return

    tmp_dir = tempfile.mkdtemp(prefix="ytm_wpn_")
    try:
        dst = os.path.join(tmp_dir, "wpn.db")
        shutil.copy2(src, dst)
        for ext in ("-wal", "-shm"):
            if os.path.exists(src + ext):
                shutil.copy2(src + ext, dst + ext)

        conn = sqlite3.connect(dst)
        cur = conn.cursor()
        if since_time <= 0:
            row = cur.execute(
                "SELECT COALESCE(MAX(ArrivalTime), 0) FROM Notification WHERE Type = 'toast'"
            ).fetchone()
            conn.close()
            print(json.dumps({"latestTime": int(row[0] or 0)}))
            return

        rows = cur.execute(
            """
            SELECT n.Id, COALESCE(h.PrimaryId, ''), n.ArrivalTime, n.Payload
            FROM Notification n
            LEFT JOIN NotificationHandler h ON n.HandlerId = h.RecordId
            WHERE n.Type = 'toast' AND n.ArrivalTime > ?
            ORDER BY n.ArrivalTime ASC
            LIMIT 5
            """,
            (since_time,),
        ).fetchall()
        conn.close()

        out = []
        for row_id, primary_id, arrival_time, payload in rows:
            texts = extract_texts(payload)
            if not texts:
                continue
            out.append({
                "id": int(row_id),
                "appId": str(primary_id),
                "arrivalTime": int(arrival_time),
                "title": texts[0] if len(texts) > 0 else "",
                "body": " - ".join(texts[1:3]) if len(texts) > 1 else "",
            })
        print(json.dumps(out, ensure_ascii=True))
    except Exception:
        print("[]")
    finally:
        shutil.rmtree(tmp_dir, ignore_errors=True)


if __name__ == "__main__":
    main()
