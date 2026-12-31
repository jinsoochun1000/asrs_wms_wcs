using AsrsDemo.Domain.Items;

namespace AsrsDemo.Infrastructure.Seeding;

/// <summary>데모 품목 30종(A 6, B 9, C 15). 품명은 모두 가상이다.</summary>
internal static class DemoItems
{
    public static IReadOnlyList<Item> Create() =>
    [
        new("ITM-A01", "한빛샘 생수 2L", AbcClass.A, 2.1, 384, HeightClass.Low, 365, 8),
        new("ITM-A02", "고운결 두루마리 휴지", AbcClass.A, 0.9, 240, HeightClass.High, null, 6),
        new("ITM-A03", "아침들 즉석밥 24입", AbcClass.A, 5.4, 120, HeightClass.Low, 270, 8),
        new("ITM-A04", "맑은숲 세탁세제 3L", AbcClass.A, 3.3, 240, HeightClass.Low, null, 6),
        new("ITM-A05", "불꽃면 매운라면 40입", AbcClass.A, 5.2, 90, HeightClass.High, 180, 8),
        new("ITM-A06", "톡톡이 탄산수 500ml", AbcClass.A, 10.8, 84, HeightClass.Low, 365, 6),

        new("ITM-B01", "새벽향 드립커피 100입", AbcClass.B, 1.4, 200, HeightClass.Low, 365, 4),
        new("ITM-B02", "들꽃 주방세제 1L", AbcClass.B, 1.1, 480, HeightClass.Low, null, 4),
        new("ITM-B03", "참고소 참기름 320ml", AbcClass.B, 0.6, 720, HeightClass.Low, 540, 3),
        new("ITM-B04", "포근해 물티슈 100매", AbcClass.B, 0.7, 600, HeightClass.High, 730, 4),
        new("ITM-B05", "바른콩 두유 190ml", AbcClass.B, 4.8, 150, HeightClass.Low, 210, 4),
        new("ITM-B06", "산들 올리브유 900ml", AbcClass.B, 1.3, 500, HeightClass.Low, 540, 3),
        new("ITM-B07", "단단박스 택배상자 5호", AbcClass.B, 0.4, 800, HeightClass.High, null, 3),
        new("ITM-B08", "햇살담은 식용유 1.8L", AbcClass.B, 1.8, 432, HeightClass.Low, 540, 4),
        new("ITM-B09", "하루한줌 견과 30입", AbcClass.B, 0.8, 360, HeightClass.Low, 180, 3),

        new("ITM-C01", "별빛 LED 전구 10입", AbcClass.C, 0.9, 320, HeightClass.Low, null, 1),
        new("ITM-C02", "든든 공구함 중형", AbcClass.C, 3.6, 72, HeightClass.High, null, 1),
        new("ITM-C03", "윤슬 유리컵 6입", AbcClass.C, 2.2, 180, HeightClass.Low, null, 1),
        new("ITM-C04", "쉼표 캠핑의자", AbcClass.C, 4.1, 48, HeightClass.High, null, 1),
        new("ITM-C05", "새움 배양토 20L", AbcClass.C, 9.5, 96, HeightClass.Low, null, 1),
        new("ITM-C06", "꼼꼼 청소솔 세트", AbcClass.C, 0.5, 400, HeightClass.Low, null, 1),
        new("ITM-C07", "하늘 우산 자동 3단", AbcClass.C, 0.4, 500, HeightClass.Low, null, 1),
        new("ITM-C08", "차분한 허브티 50입", AbcClass.C, 0.2, 900, HeightClass.Low, 730, 1),
        new("ITM-C09", "튼튼 멀티탭 5구", AbcClass.C, 0.6, 480, HeightClass.Low, null, 1),
        new("ITM-C10", "반짝 자동차왁스 500ml", AbcClass.C, 0.7, 600, HeightClass.Low, 1095, 1),
        new("ITM-C11", "너른 접이식 테이블", AbcClass.C, 11.0, 40, HeightClass.High, null, 1),
        new("ITM-C12", "또박 복사용지 A4", AbcClass.C, 12.4, 72, HeightClass.Low, null, 2),
        new("ITM-C13", "멍멍이 사료 10kg", AbcClass.C, 10.2, 80, HeightClass.Low, 365, 2),
        new("ITM-C14", "솜사탕 겨울이불", AbcClass.C, 2.8, 60, HeightClass.High, null, 1),
        new("ITM-C15", "차곡 수납박스 50L", AbcClass.C, 1.9, 90, HeightClass.High, null, 1),
    ];
}
