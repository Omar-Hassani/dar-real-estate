import { Translation } from 'primeng/api';

/** PrimeNG built-in strings (dialogs, calendars, empty messages). */
export const PRIMENG_AR: Translation = {
  accept: 'نعم',
  reject: 'لا',
  choose: 'اختر',
  upload: 'رفع',
  cancel: 'إلغاء',
  clear: 'مسح',
  apply: 'تطبيق',
  emptyMessage: 'لا توجد خيارات',
  emptyFilterMessage: 'لا توجد نتائج',
  emptySearchMessage: 'لا توجد نتائج',
  searchMessage: '{0} نتيجة متاحة',
  selectionMessage: 'تم اختيار {0}',
  dayNames: ['الأحد', 'الاثنين', 'الثلاثاء', 'الأربعاء', 'الخميس', 'الجمعة', 'السبت'],
  dayNamesShort: ['أحد', 'اثنين', 'ثلاثاء', 'أربعاء', 'خميس', 'جمعة', 'سبت'],
  dayNamesMin: ['ح', 'ن', 'ث', 'ر', 'خ', 'ج', 'س'],
  monthNames: ['كانون الثاني', 'شباط', 'آذار', 'نيسان', 'أيار', 'حزيران', 'تموز', 'آب', 'أيلول', 'تشرين الأول', 'تشرين الثاني', 'كانون الأول'],
  monthNamesShort: ['ك2', 'شباط', 'آذار', 'نيسان', 'أيار', 'حزيران', 'تموز', 'آب', 'أيلول', 'ت1', 'ت2', 'ك1'],
  today: 'اليوم',
  weekHeader: 'أسبوع',
  firstDayOfWeek: 6,
  aria: { close: 'إغلاق', previous: 'السابق', next: 'التالي', navigation: 'تنقل' } as Translation['aria']
};

export const PRIMENG_EN: Translation = {
  accept: 'Yes',
  reject: 'No',
  choose: 'Choose',
  upload: 'Upload',
  cancel: 'Cancel',
  clear: 'Clear',
  apply: 'Apply',
  emptyMessage: 'No options',
  emptyFilterMessage: 'No results',
  emptySearchMessage: 'No results',
  today: 'Today',
  firstDayOfWeek: 1
};
