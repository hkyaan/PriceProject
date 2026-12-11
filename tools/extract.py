"""Собирает CSV для импорта из файлов Росстата sred_potreb_cen_ГГГГ.xlsx.

Использование: python3 tools/extract.py <папка_скриптов> <выходной.csv> <файл1.xlsx> [<файл2.xlsx> ...]
"""
import re
import sys

sys.path.insert(0, sys.argv[1])
import xlsx  # noqa: E402

# Наше название -> (название в таблице Росстата, категория, единица)
PRODUCTS = {
    "Хлеб пшеничный": ("Хлеб и булочные изделия из пшеничной муки различных сортов, кг", "Хлеб и крупы", "кг"),
    "Рис шлифованный": ("Рис шлифованный, кг", "Хлеб и крупы", "кг"),
    "Крупа гречневая": ("Крупа гречневая-ядрица, кг", "Хлеб и крупы", "кг"),
    "Молоко питьевое": ("Молоко питьевое цельное пастеризованное 2,5-3,2% жирности, л", "Молочные продукты", "л"),
    "Масло сливочное": ("Масло сливочное, кг", "Молочные продукты", "кг"),
    "Сыр твёрдый": ("Сыры твердые, полутвердые и мягкие, кг", "Молочные продукты", "кг"),
    "Яйца куриные": ("Яйца куриные, 10 шт.", "Мясо и яйца", "10 шт"),
    "Говядина": ("Говядина (кроме бескостного мяса), кг", "Мясо и яйца", "кг"),
    "Куры (тушки)": ("Куры охлажденные и мороженые, кг", "Мясо и яйца", "кг"),
    "Картофель": ("Картофель, кг", "Овощи и фрукты", "кг"),
    "Морковь": ("Морковь, кг", "Овощи и фрукты", "кг"),
    "Лук репчатый": ("Лук репчатый, кг", "Овощи и фрукты", "кг"),
    "Помидоры свежие": ("Помидоры свежие, кг", "Овощи и фрукты", "кг"),
    "Огурцы свежие": ("Огурцы свежие, кг", "Овощи и фрукты", "кг"),
    "Яблоки": ("Яблоки, кг", "Овощи и фрукты", "кг"),
    "Бананы": ("Бананы, кг", "Овощи и фрукты", "кг"),
    "Сахар-песок": ("Сахар-песок, кг", "Бакалея", "кг"),
    "Масло подсолнечное": ("Масло подсолнечное, л", "Бакалея", "л"),
}

# Прежние названия позиций в таблицах прошлых лет
ALIASES = {"Сыры сычужные твердые и мягкие, кг": "Сыр твёрдый"}

# Код территории (ОКАТО) -> наше название региона
REGIONS = {
    45000000000: "Москва",
    40000000000: "Санкт-Петербург",
    92000000000: "Республика Татарстан",
    50000000000: "Новосибирская область",
}


def norm(text):
    return re.sub(r"\s+", " ", str(text)).strip().lower()


def main():
    out_path, files = sys.argv[2], sys.argv[3:]
    lines = ["Товар;Регион;Год;Месяц;Цена;Категория;Единица"]
    missing = []
    for path in files:
        for sheet, target in xlsx.sheets(path):
            m = re.fullmatch(r"(\d{2})\((\d{4})\)", sheet)
            if not m:
                continue
            month, year = int(m.group(1)), int(m.group(2))
            data = xlsx.rows(path, target)
            # Строка заголовка — та, где есть название хотя бы одного товара.
            wanted = {norm(v[0]): k for k, v in PRODUCTS.items()}
            wanted.update({norm(a): k for a, k in ALIASES.items()})
            columns = {}
            for row in data[:10]:
                for i, cell in enumerate(row):
                    if cell is not None and norm(cell) in wanted:
                        columns[wanted[norm(cell)]] = i
                if len(columns) == len(PRODUCTS):
                    break
            for product in PRODUCTS:
                if product not in columns:
                    missing.append(f"{sheet}: нет столбца «{product}»")
            for row in data:
                if not row or not isinstance(row[0], float) or int(row[0]) not in REGIONS:
                    continue
                region = REGIONS[int(row[0])]
                for product, col in columns.items():
                    value = row[col] if col < len(row) else None
                    if not isinstance(value, float) or value <= 0:
                        missing.append(f"{sheet}: {region} / {product}: {value!r}")
                        continue
                    _, category, unit = PRODUCTS[product]
                    price = f"{value:.2f}".replace(".", ",")
                    lines.append(f"{product};{region};{year};{month};{price};{category};{unit}")
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    print("строк с ценами:", len(lines) - 1)
    print("пропусков:", len(missing))
    for item in missing[:20]:
        print("  ", item)


main()
